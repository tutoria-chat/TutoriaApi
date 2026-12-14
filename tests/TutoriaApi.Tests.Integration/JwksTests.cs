using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace TutoriaApi.Tests.Integration;

[Collection(ApiCollection.Name)]
[Trait("Category", "Integration")]
public class JwksDefaultTests
{
    private readonly ApiFactory _factory;

    public JwksDefaultTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task NotConfigured_EmptyKeySet_AndHs256Tokens()
    {
        var response = await _factory.CreateClient().GetAsync("/.well-known/jwks.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("{\"keys\":[]}", await response.Content.ReadAsStringAsync());
        Assert.Equal("HS256", new JwtSecurityTokenHandler().ReadJwtToken(_factory.World.A.ManagerToken).Header.Alg);
    }
}

/// <summary>The same API with Jwt:RsaPrivateKeyPem / Jwt:RsaKeyId set (a key made for this run).</summary>
public class RsaApiFactory : ApiFactory
{
    public const string KeyId = "it-2026-12";
    public static readonly string Pem = RSA.Create(2048).ExportRSAPrivateKeyPem();

    protected override IDictionary<string, string?> ExtraSettings => new Dictionary<string, string?>
    {
        ["Jwt:RsaPrivateKeyPem"] = Pem,
        ["Jwt:RsaKeyId"] = KeyId,
    };
}

[CollectionDefinition(Name)]
public sealed class RsaApiCollection : ICollectionFixture<RsaApiFactory>
{
    public const string Name = "api-rsa";
}

[Collection(RsaApiCollection.Name)]
[Trait("Category", "Integration")]
public class JwksRs256Tests
{
    private readonly RsaApiFactory _factory;

    public JwksRs256Tests(RsaApiFactory factory) => _factory = factory;

    private HttpClient Client(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Configured_Rs256Tokens_JwksAndHs256Transition()
    {
        var jwks = JsonDocument.Parse(await (await _factory.CreateClient().GetAsync("/.well-known/jwks.json")).Content.ReadAsStringAsync());
        var key = Assert.Single(jwks.RootElement.GetProperty("keys").EnumerateArray());
        Assert.Equal(RsaApiFactory.KeyId, key.GetProperty("kid").GetString());

        // A password login now yields RS256 tokens with the kid; the API accepts them.
        var login = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new
        {
            username = "zza-manager", password = TwoInstitutions.StaffPassword,
            clientId = TwoInstitutions.ClientId, clientSecret = TwoInstitutions.ClientSecret,
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = JsonDocument.Parse(await login.Content.ReadAsStringAsync()).RootElement;
        var access = body.GetProperty("accessToken").GetString()!;
        var header = new JwtSecurityTokenHandler().ReadJwtToken(access).Header;
        Assert.Equal("RS256", header.Alg);
        Assert.Equal(RsaApiFactory.KeyId, header.Kid);
        Assert.Equal(HttpStatusCode.OK, (await Client(access).GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client(access).GetAsync("/api/auth/validate-token")).StatusCode);
        var refreshed = await _factory.CreateClient().PostAsJsonAsync("/api/auth/refresh",
            new { refreshToken = body.GetProperty("refreshToken").GetString() });
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);

        // Tokens issued before the switch (HS256) keep working until they expire.
        var hs256 = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            "TutoriaAuthApi", "TutoriaApi",
            new[]
            {
                new Claim(ClaimTypes.NameIdentifier, _factory.World.A.ManagerId.ToString()),
                new Claim(ClaimTypes.Role, "manager"), new Claim("type", "manager"),
            },
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ApiFactory.JwtSecret)), SecurityAlgorithms.HmacSha256)));
        Assert.Equal(HttpStatusCode.OK, (await Client(hs256).GetAsync("/api/auth/me")).StatusCode);

        // A token signed with some other RSA key is refused.
        var forged = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            "TutoriaAuthApi", "TutoriaApi",
            new[] { new Claim(ClaimTypes.NameIdentifier, "1"), new Claim("type", "super_admin") },
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new RsaSecurityKey(RSA.Create(2048)) { KeyId = RsaApiFactory.KeyId }, SecurityAlgorithms.RsaSha256)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(forged).GetAsync("/api/auth/me")).StatusCode);
    }
}
