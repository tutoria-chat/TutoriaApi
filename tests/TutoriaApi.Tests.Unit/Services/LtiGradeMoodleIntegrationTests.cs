using System.Text.Json;
using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Services;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

/// <summary>
/// LTI AGS + NRPS against a real Moodle (the local quiz-tutoria-test container). Runs only when
/// LTI_IT_DIR points at a folder with tool.json (typeid, clientid, token, lineitems, memberships,
/// students[] from Moodle) and tool_private.pem (the key whose public half Moodle has).
/// Elsewhere (CI) it returns at once.
/// </summary>
public class LtiGradeMoodleIntegrationTests
{
    [Fact]
    public async Task Moodle_TokenLineItemRosterAndScore()
    {
        var dir = Environment.GetEnvironmentVariable("LTI_IT_DIR");
        if (string.IsNullOrEmpty(dir) || !System.IO.File.Exists(Path.Combine(dir, "tool.json"))) return;

        using var tool = JsonDocument.Parse(System.IO.File.ReadAllText(Path.Combine(dir, "tool.json")));
        var root = tool.RootElement;
        var student = root.GetProperty("students").EnumerateArray()
            .First(s => !string.IsNullOrEmpty(s.GetProperty("idnumber").GetString()));
        var matricula = student.GetProperty("idnumber").GetString()!;

        var keys = new Mock<ILtiToolKeyRepository>();
        keys.Setup(k => k.GetActiveAsync()).ReturnsAsync(new LtiToolKey
        {
            Kid = "it", IsActive = true,
            PrivateKeyPem = System.IO.File.ReadAllText(Path.Combine(dir, "tool_private.pem")),
            PublicKeyPem = "",
        });
        var http = new Mock<IHttpClientFactory>();
        var log = new LoggingHandler(Path.Combine(dir, "it-http.log"));
        http.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(log, disposeHandler: false));
        var protection = new LtiKeyProtectionService(keys.Object,
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(), Mock.Of<ILogger<LtiKeyProtectionService>>());
        var service = new LtiGradeService(keys.Object, protection, http.Object, Mock.Of<ILogger<LtiGradeService>>());

        var mapping = new LtiContextMapping
        {
            Id = 1, ContextId = "8", CourseId = 1,
            AgsLineItemsUrl = root.GetProperty("lineitems").GetString(),
            AgsScopes = "https://purl.imsglobal.org/spec/lti-ags/scope/lineitem "
                + "https://purl.imsglobal.org/spec/lti-ags/scope/result.readonly "
                + "https://purl.imsglobal.org/spec/lti-ags/scope/score",
            NrpsMembershipsUrl = root.GetProperty("memberships").GetString(),
            LtiRegistration = new LtiRegistration
            {
                Issuer = "http://localhost:8091", ClientId = root.GetProperty("clientid").GetString()!,
                AuthLoginUrl = "http://localhost:8091/mod/lti/auth.php",
                AuthTokenUrl = root.GetProperty("token").GetString()!,
                KeySetUrl = "http://localhost:8091/mod/lti/certs.php",
            },
        };

        var session = await service.OpenAsync(mapping);
        Assert.False(string.IsNullOrEmpty(session.Token));

        var examId = 900_000 + DateTime.UtcNow.Minute; // fresh column per run hour-minute
        var lineItem = await service.EnsureLineItemAsync(session, examId, "Prova IT Tutoria", 10m);
        Assert.Equal(lineItem, await service.EnsureLineItemAsync(session, examId, "Prova IT Tutoria", 10m));

        var members = await service.GetMembersAsync(session);
        var member = GradeDeliveryService.MatchMember(members, matricula, null);
        Assert.NotNull(member);

        await service.PostScoreAsync(session, lineItem, member!.UserId, 7.5m, 10m);
        System.IO.File.WriteAllText(Path.Combine(dir, "it-result.json"), JsonSerializer.Serialize(new
        {
            lineItem, member.UserId, matricula, moodleUserId = student.GetProperty("id").GetInt32(), members = members.Count,
        }));
    }

    /// <summary>Writes every request/response to a local file, to see what the LMS answered.</summary>
    private sealed class LoggingHandler : DelegatingHandler
    {
        private readonly string _path;
        public LoggingHandler(string path) : base(new HttpClientHandler()) { _path = path; System.IO.File.WriteAllText(path, ""); }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            var response = await base.SendAsync(request, ct);
            var answer = await response.Content.ReadAsStringAsync(ct);
            System.IO.File.AppendAllText(_path, $"{request.Method} {request.RequestUri}\n{request.Content?.Headers.ContentType}\n"
                + $"{(body.Contains("client_assertion") ? "[form]" : body)}\n=> {(int)response.StatusCode} {answer[..Math.Min(answer.Length, 400)]}\n\n");
            return response;
        }
    }
}
