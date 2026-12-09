using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Infrastructure.Services;

/// <summary>
/// LTI Advantage calls back into the LMS for Provas grades: an OAuth2 client_credentials token
/// (signed with our tool key), the exam's line item (one gradebook column per exam, found by
/// resourceId "tutoria-exam-{id}"), the course roster (NRPS) and the scores (AGS).
/// </summary>
public class LtiGradeService : ILtiGradeService
{
    public const string HttpClientName = GradeDeliveryService.HttpClientName;
    private const string ScopeLineItem = "https://purl.imsglobal.org/spec/lti-ags/scope/lineitem";
    private const string ScopeScore = "https://purl.imsglobal.org/spec/lti-ags/scope/score";
    private const string ScopeRoster = "https://purl.imsglobal.org/spec/lti-nrps/scope/contextmembership.readonly";

    private readonly ILtiToolKeyRepository _keys;
    private readonly ILtiKeyProtectionService _keyProtection;
    private readonly IHttpClientFactory _http;
    private readonly ILogger<LtiGradeService> _logger;

    public LtiGradeService(ILtiToolKeyRepository keys, ILtiKeyProtectionService keyProtection, IHttpClientFactory http,
        ILogger<LtiGradeService> logger)
    {
        _keys = keys;
        _keyProtection = keyProtection;
        _http = http;
        _logger = logger;
    }

    public async Task<LtiGradeSession> OpenAsync(LtiContextMapping mapping)
    {
        var registration = mapping.LtiRegistration
            ?? throw new InvalidOperationException("Mapping loaded without its registration.");
        if (string.IsNullOrEmpty(mapping.AgsLineItemsUrl))
            throw new LtiGradeException("O AVA não liberou o serviço de notas (AGS) para esta disciplina.", permanent: true);

        var granted = (mapping.AgsScopes ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (!granted.Contains(ScopeScore))
            throw new LtiGradeException("O AVA não permite que a Tutoria envie notas nesta disciplina (escopo score).", permanent: true);
        var scopes = new List<string> { ScopeScore };
        if (granted.Contains(ScopeLineItem)) scopes.Add(ScopeLineItem);
        if (!string.IsNullOrEmpty(mapping.NrpsMembershipsUrl)) scopes.Add(ScopeRoster);

        var key = await _keys.GetActiveAsync()
            ?? throw new LtiGradeException("A chave LTI da Tutoria ainda não existe (faça um primeiro lançamento).", permanent: true);

        var assertion = BuildClientAssertion(registration.ClientId, registration.AuthTokenUrl, key.Kid,
            _keyProtection.Unprotect(key));
        var client = _http.CreateClient(HttpClientName);
        using var response = await client.PostAsync(registration.AuthTokenUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer",
            ["client_assertion"] = assertion,
            ["scope"] = string.Join(' ', scopes),
        }));
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new LtiGradeException($"O AVA recusou o token ({(int)response.StatusCode}): {Short(body)}", (int)response.StatusCode);

        var token = Str(JsonNode.Parse(body)?["access_token"])
            ?? throw new LtiGradeException("O AVA respondeu sem access_token.");
        return new LtiGradeSession(mapping, token, scopes.Contains(ScopeLineItem), scopes.Contains(ScopeRoster));
    }

    public async Task<string> EnsureLineItemAsync(LtiGradeSession session, int examId, string label, decimal maxScore)
    {
        var resourceId = $"tutoria-exam-{examId}";
        var lineItems = session.Mapping.AgsLineItemsUrl!;

        using (var get = Request(HttpMethod.Get, AddQuery(lineItems, "resource_id", resourceId), session.Token,
                   "application/vnd.ims.lis.v2.lineitemcontainer+json"))
        {
            var (status, body) = await SendAsync(get);
            if (status is >= 200 and < 300)
            {
                var found = JsonNode.Parse(body) as JsonArray;
                var match = found?.FirstOrDefault(n => Str(n?["resourceId"]) == resourceId);
                if (Str(match?["id"]) is { } id) return id;
            }
            else
            {
                throw new LtiGradeException($"O AVA não listou as colunas de nota ({status}): {Short(body)}", status);
            }
        }

        if (!session.CanManageLineItems)
            throw new LtiGradeException("O AVA não permite criar a coluna de nota desta prova (escopo lineitem).", permanent: true);

        using var post = Request(HttpMethod.Post, lineItems, session.Token, null);
        post.Content = JsonContent(new
        {
            scoreMaximum = maxScore,
            label = Short(label, 200),
            resourceId,
            tag = "tutoria-prova",
        }, "application/vnd.ims.lis.v2.lineitem+json");
        var (createStatus, created) = await SendAsync(post);
        if (createStatus is < 200 or >= 300)
            throw new LtiGradeException($"O AVA não criou a coluna de nota ({createStatus}): {Short(created)}", createStatus);
        return Str(JsonNode.Parse(created)?["id"])
            ?? throw new LtiGradeException("O AVA criou a coluna de nota sem devolver o id.");
    }

    public async Task<List<LtiMember>> GetMembersAsync(LtiGradeSession session)
    {
        if (!session.CanReadRoster || string.IsNullOrEmpty(session.Mapping.NrpsMembershipsUrl))
            throw new LtiGradeException("O AVA não liberou a lista de participantes (NRPS) para esta disciplina.", permanent: true);

        var members = new List<LtiMember>();
        string? url = session.Mapping.NrpsMembershipsUrl;
        for (var page = 0; url != null && page < 50; page++)
        {
            using var req = Request(HttpMethod.Get, url, session.Token, "application/vnd.ims.lti-nrps.v2.membershipcontainer+json");
            var client = _http.CreateClient(HttpClientName);
            using var response = await client.SendAsync(req);
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                throw new LtiGradeException($"O AVA não devolveu os participantes ({(int)response.StatusCode}): {Short(body)}", (int)response.StatusCode);

            if (JsonNode.Parse(body)?["members"] is JsonArray list)
            {
                foreach (var m in list)
                {
                    var userId = Str(m?["user_id"]);
                    if (string.IsNullOrEmpty(userId)) continue;
                    members.Add(new LtiMember(userId,
                        Str(m?["lis_person_sourcedid"]),
                        Str(m?["email"])));
                }
            }
            url = NextLink(response.Headers);
        }
        return members;
    }

    public async Task PostScoreAsync(LtiGradeSession session, string lineItemUrl, string userId, decimal? score, decimal maxScore)
    {
        using var req = Request(HttpMethod.Post, ScoresUrl(lineItemUrl), session.Token, null);
        var payload = new Dictionary<string, object?>
        {
            ["userId"] = userId,
            ["timestamp"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture),
        };
        if (score.HasValue)
        {
            payload["scoreGiven"] = score.Value;
            payload["scoreMaximum"] = maxScore;
            payload["activityProgress"] = "Completed";
            payload["gradingProgress"] = "FullyGraded";
        }
        else
        {
            // The professor reopened the correction: the grade leaves the gradebook until released again.
            payload["activityProgress"] = "Submitted";
            payload["gradingProgress"] = "PendingManual";
        }
        req.Content = JsonContent(payload, "application/vnd.ims.lis.v1.score+json");
        var (status, body) = await SendAsync(req);
        if (status is < 200 or >= 300)
            throw new LtiGradeException($"O AVA recusou a nota ({status}): {Short(body)}", status);
    }

    // ---------------- helpers (public for the tests) ----------------

    /// <summary>The scores endpoint of a line item: "/scores" goes before any query string.</summary>
    public static string ScoresUrl(string lineItemUrl)
    {
        var q = lineItemUrl.IndexOf('?');
        return q < 0 ? lineItemUrl.TrimEnd('/') + "/scores" : lineItemUrl[..q].TrimEnd('/') + "/scores" + lineItemUrl[q..];
    }

    public static string AddQuery(string url, string name, string value)
        => url + (url.Contains('?') ? "&" : "?") + Uri.EscapeDataString(name) + "=" + Uri.EscapeDataString(value);

    /// <summary>The rel="next" URL of an NRPS Link header, if any.</summary>
    public static string? NextLink(HttpResponseHeaders headers)
    {
        if (!headers.TryGetValues("Link", out var values)) return null;
        foreach (var part in values.SelectMany(v => v.Split(',')))
        {
            var seg = part.Split(';');
            if (seg.Length > 1 && seg.Skip(1).Any(s => s.Trim().Replace(" ", "") is "rel=\"next\"" or "rel=next"))
                return seg[0].Trim().TrimStart('<').TrimEnd('>');
        }
        return null;
    }

    private static string BuildClientAssertion(string clientId, string tokenUrl, string kid, string privateKeyPem)
    {
        var rsa = RSA.Create();
        rsa.ImportFromPem(privateKeyPem);
        var credentials = new SigningCredentials(new RsaSecurityKey(rsa) { KeyId = kid }, SecurityAlgorithms.RsaSha256)
        {
            CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false },
        };
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: clientId,
            audience: tokenUrl,
            claims: new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, clientId),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            },
            notBefore: now.AddSeconds(-5),
            expires: now.AddMinutes(5),
            signingCredentials: credentials);
        token.Payload[JwtRegisteredClaimNames.Iat] = new DateTimeOffset(now).ToUnixTimeSeconds();
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>JSON body with the bare IMS media type: Moodle compares it exactly, so no "; charset=utf-8".</summary>
    private static StringContent JsonContent(object payload, string mediaType)
    {
        var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return content;
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string token, string? accept)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (accept != null) req.Headers.Accept.ParseAdd(accept);
        return req;
    }

    private async Task<(int, string)> SendAsync(HttpRequestMessage req)
    {
        var client = _http.CreateClient(HttpClientName);
        using var response = await client.SendAsync(req);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>A JSON value as text: LMSs send ids as strings or numbers (Moodle's NRPS user_id is a number).</summary>
    public static string? Str(JsonNode? node) => node switch
    {
        null => null,
        JsonValue v when v.TryGetValue<string>(out var text) => text,
        JsonValue v => v.ToJsonString(),
        _ => null,
    };

    private static string Short(string? text, int max = 300) => Core.Utilities.GradeDeliveryRules.Truncate(text, max);
}
