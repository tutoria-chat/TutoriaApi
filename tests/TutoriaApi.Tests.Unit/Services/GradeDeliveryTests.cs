using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;
using TutoriaApi.Infrastructure.Export;
using TutoriaApi.Infrastructure.Services;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

/// <summary>Provas phase 3: exports, the institution's REST endpoint and the LMS gradebook (LTI AGS).</summary>
public class GradeDeliveryTests
{
    private const string ServerKey = "test-server-key-0123456789-abcdefghij";

    // ---------------- rules ----------------

    [Fact]
    public void Retries_BackOffThenFail()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(now.AddMinutes(1), GradeDeliveryRules.NextRetryAt(1, now));
        Assert.Equal(now.AddMinutes(5), GradeDeliveryRules.NextRetryAt(2, now));
        Assert.Equal(now.AddHours(12), GradeDeliveryRules.NextRetryAt(6, now));
        Assert.Null(GradeDeliveryRules.NextRetryAt(GradeDeliveryRules.MaxAttempts, now));
    }

    [Theory]
    [InlineData("https://sis.uni.br/notas", true)]
    [InlineData("http://sis.uni.br/notas", false)]
    [InlineData("https://localhost/x", false)]
    [InlineData("https://127.0.0.1/x", false)]
    [InlineData("https://169.254.169.254/latest/meta-data", false)]
    [InlineData("https://10.0.0.5/x", false)]
    [InlineData("https://user:pw@sis.uni.br/x", false)]
    [InlineData("https://api.internal/x", false)]
    [InlineData("not a url", false)]
    public void Url_OnlyPublicHttps(string url, bool ok) => Assert.Equal(ok, GradePush.ValidateUrl(url) == null);

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("192.168.1.10", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("2606:4700::1111", true)]
    public void Ip_PublicCheck(string ip, bool ok) => Assert.Equal(ok, GradePush.IsPublic(IPAddress.Parse(ip)));

    [Fact]
    public void Secret_DerivedPerUniversityAndVersion()
    {
        var a = GradePush.DeriveSecret(ServerKey, 10, 1);
        Assert.StartsWith("tgs_", a);
        Assert.Equal(a, GradePush.DeriveSecret(ServerKey, 10, 1));
        Assert.NotEqual(a, GradePush.DeriveSecret(ServerKey, 10, 2));
        Assert.NotEqual(a, GradePush.DeriveSecret(ServerKey, 11, 1));
    }

    [Fact]
    public void Signature_IsHmacOfTimestampAndBody()
    {
        using var hmac = new System.Security.Cryptography.HMACSHA256(Encoding.UTF8.GetBytes("s3cret"));
        var expected = "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes("1700000000.{\"a\":1}"))).ToLowerInvariant();
        Assert.Equal(expected, GradePush.Sign("s3cret", 1700000000, "{\"a\":1}"));
    }

    // ---------------- exports ----------------

    private static ExamGradebook Book(string name = "Ana Lima")
    {
        var row = new ExamGradebookRow(3, name, "2024001", 70, 1, "submitted", "approved",
            new DateTime(2026, 12, 8, 15, 0, 0, DateTimeKind.Utc), 7.5m, 10m, 75m, null, false,
            new Dictionary<int, decimal?> { [1] = 5m, [2] = 2.5m });
        return new ExamGradebook(7, 10, "P1 — Direito Penal", "Direito Penal", "DP1", 10m,
            new List<ExamGradebookQuestion> { new(1, 1, "open", 5m), new(2, 2, "multiple_choice", 5m) },
            new List<ExamGradebookRow> { row });
    }

    [Fact]
    public void Csv_PortugueseExcel_WithBomAndDecimalComma()
    {
        var book = Book();
        var bytes = ExamExport.Csv(ExamExport.Header(book), book.Rows.Select(r => ExamExport.Row(book, r)).ToList());
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3));
        var text = Encoding.UTF8.GetString(bytes.Skip(3).ToArray());
        Assert.StartsWith("Matrícula;Nome;Tentativa;Situação;Entregue em;Q1 (5 pts);Q2 (5 pts);Nota;Máximo;%;Liberada em\r\n".Replace("\r\n", Environment.NewLine), text);
        Assert.Contains("2024001;Ana Lima;1;Corrigida;08/12/2026 12:00;5;2,5;7,5;10;75;", text);
        Assert.DoesNotContain("integridade", text); // signals never leave in grade files
    }

    [Fact]
    public void Csv_NameCannotRunAsFormula()
    {
        var book = Book("=HYPERLINK(\"http://x\")");
        var text = Encoding.UTF8.GetString(ExamExport.Csv(ExamExport.Header(book),
            book.Rows.Select(r => ExamExport.Row(book, r)).ToList()));
        Assert.Contains("\"'=HYPERLINK(\"\"http://x\"\")\"", text);
    }

    [Fact]
    public void FileName_IsASlug()
        => Assert.Equal("notas-p1-direito-penal-7.xlsx", ExamExport.FileName(Book(), "xlsx"));

    [Fact]
    public void Xlsx_IsAValidWorkbook()
    {
        var book = Book("Ana & <Lima>");
        var bytes = SimpleXlsxWriter.Write("Notas", ExamExport.Header(book), book.Rows.Select(r => ExamExport.Row(book, r)).ToList());
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        Assert.NotNull(zip.GetEntry("xl/workbook.xml"));
        using var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var sheet = reader.ReadToEnd();
        System.Xml.Linq.XDocument.Parse(sheet); // well-formed
        Assert.Contains("Ana &amp; &lt;Lima&gt;", sheet);
        Assert.Contains("<v>7.5</v>", sheet);
        Assert.Equal("A", SimpleXlsxWriter.ColumnName(0));
        Assert.Equal("Z", SimpleXlsxWriter.ColumnName(25));
        Assert.Equal("AA", SimpleXlsxWriter.ColumnName(26));
    }

    // ---------------- LTI helpers ----------------

    [Theory]
    [InlineData("https://lms/lineitems/5/lineitem?type_id=1", "https://lms/lineitems/5/lineitem/scores?type_id=1")]
    [InlineData("https://lms/lineitems/5", "https://lms/lineitems/5/scores")]
    public void ScoresUrl_GoesBeforeTheQuery(string lineItem, string expected)
        => Assert.Equal(expected, LtiGradeService.ScoresUrl(lineItem));

    [Fact]
    public void NrpsNextLink_IsRead()
    {
        var response = new HttpResponseMessage();
        response.Headers.TryAddWithoutValidation("Link", "<https://lms/members?page=2>; rel=\"next\", <https://lms/members?page=1>; rel=\"first\"");
        Assert.Equal("https://lms/members?page=2", LtiGradeService.NextLink(response.Headers));
    }

    [Fact]
    public void LmsIds_StringOrNumber()
    {
        // Moodle's NRPS sends user_id as a number.
        Assert.Equal("47", LtiGradeService.Str(System.Text.Json.Nodes.JsonNode.Parse("{\"user_id\":47}")!["user_id"]));
        Assert.Equal("abc", LtiGradeService.Str(System.Text.Json.Nodes.JsonNode.Parse("{\"user_id\":\"abc\"}")!["user_id"]));
        Assert.Null(LtiGradeService.Str(null));
    }

    [Fact]
    public void Member_MatchedByMatriculaThenEmail()
    {
        var members = new[] { new LtiMember("u1", "2024001", "a@x.com"), new LtiMember("u2", null, "b@x.com") };
        Assert.Equal("u1", GradeDeliveryService.MatchMember(members, " 2024001 ", null)!.UserId);
        Assert.Equal("u2", GradeDeliveryService.MatchMember(members, "999", "B@X.com")!.UserId);
        Assert.Null(GradeDeliveryService.MatchMember(members, "999", "c@x.com"));
    }

    [Fact]
    public void BestReleased_IsTheHighestReleasedScore()
    {
        var attempts = new[]
        {
            new ExamAttempt { Id = 1, StudentId = 3, FinalScore = 9, ReleasedAt = null, QuestionOrderJson = "[]" },
            new ExamAttempt { Id = 2, StudentId = 3, FinalScore = 6, ReleasedAt = DateTime.UtcNow, QuestionOrderJson = "[]" },
            new ExamAttempt { Id = 3, StudentId = 3, FinalScore = 8, ReleasedAt = DateTime.UtcNow, QuestionOrderJson = "[]" },
        };
        Assert.Equal(3, GradeDeliveryService.BestReleased(attempts, 3)!.Id);
        Assert.Null(GradeDeliveryService.BestReleased(attempts, 4));
    }

    // ---------------- delivery service ----------------

    private readonly Mock<IGradeDeliveryRepository> _repo = new();
    private readonly Mock<IExamRepository> _exams = new();
    private readonly Mock<ILtiContextMappingRepository> _mappings = new();
    private readonly Mock<ILtiGradeService> _lti = new();
    private readonly StubHandler _http = new();

    private GradeDeliveryService Service()
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(_http));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GradePush:SigningKey"] = ServerKey,
        }).Build();
        return new GradeDeliveryService(_repo.Object, _exams.Object, _mappings.Object, _lti.Object, factory.Object,
            config, Mock.Of<ILogger<GradeDeliveryService>>());
    }

    private static Exam ExamWithUniversity(bool push = true)
    {
        var university = new University
        {
            Id = 10, Name = "Uni", Code = "U", HasExams = true,
            GradePushEnabled = push, GradePushUrl = "https://sis.uni.br/notas", GradePushSecretVersion = 1,
        };
        var course = new Course { Id = 5, Name = "Direito Penal", Code = "DP1", UniversityId = 10, University = university };
        var exam = new Exam { Id = 7, CourseId = 5, Course = course, Title = "P1", CreatedByUserId = 2 };
        exam.Questions.Add(new ExamQuestion { Id = 1, ExamId = 7, Type = "open", Text = "x", Points = 10 });
        return exam;
    }

    private static ExamAttempt Released(int id, int studentId, decimal score) => new()
    {
        Id = id, ExamId = 7, StudentId = studentId, AttemptNumber = 1, ReviewStatus = "approved",
        FinalScore = score, MaxScore = 10, ReleasedAt = DateTime.UtcNow, QuestionOrderJson = "[]",
        Student = new User { UserId = studentId, Username = "s", Email = $"s{studentId}@x.com", FirstName = "Ana", LastName = "Lima", UserType = "student" },
    };

    private void Due(Exam exam, List<ExamAttempt> attempts, params ExamGradeDelivery[] rows)
    {
        _repo.Setup(r => r.GetDueAsync(It.IsAny<DateTime>(), It.IsAny<int>())).ReturnsAsync(rows.ToList());
        _repo.Setup(r => r.TryClaimAsync(It.IsAny<long>(), It.IsAny<DateTime>(), It.IsAny<DateTime>())).ReturnsAsync(true);
        _exams.Setup(r => r.GetDetailAsync(exam.Id)).ReturnsAsync(exam);
        _exams.Setup(r => r.GetAttemptsWithStudentAsync(exam.Id)).ReturnsAsync(attempts);
        _exams.Setup(r => r.GetMatriculasAsync(10, It.IsAny<IReadOnlyCollection<int>>()))
            .ReturnsAsync(new Dictionary<int, string?> { [3] = "2024001", [4] = "2024002" });
    }

    private static ExamGradeDelivery Row(long id, string channel, int studentId, int? attemptId, int? mapping = null,
        string evt = "released") => new()
    {
        Id = id, ExamId = 7, StudentId = studentId, AttemptId = attemptId, Channel = channel, Event = evt,
        LtiContextMappingId = mapping, Status = "pending", NextAttemptAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
    };

    [Fact]
    public async Task Enqueue_RestPerAttempt_LtiPerStudentAndCourse()
    {
        var exam = ExamWithUniversity();
        var mapping = new LtiContextMapping { Id = 9, ContextId = "c1", CourseId = 5, AgsLineItemsUrl = "https://lms/li" };
        _mappings.Setup(m => m.GetGradebookTargetsAsync(5)).ReturnsAsync(new List<LtiContextMapping> { mapping });
        _repo.Setup(r => r.HasPendingAsync(7, 4, "lti", 9)).ReturnsAsync(true); // already queued
        List<ExamGradeDelivery>? added = null;
        _repo.Setup(r => r.AddRangeAsync(It.IsAny<IEnumerable<ExamGradeDelivery>>()))
            .Callback<IEnumerable<ExamGradeDelivery>>(rows => added = rows.ToList()).Returns(Task.CompletedTask);

        await Service().EnqueueAsync(exam, new[] { Released(1, 3, 8), Released(2, 4, 6) }, "released");

        Assert.NotNull(added);
        Assert.Equal(2, added!.Count(d => d.Channel == "rest"));
        var lti = Assert.Single(added, d => d.Channel == "lti");
        Assert.Equal(3, lti.StudentId);
        Assert.Equal(9, lti.LtiContextMappingId);
    }

    [Fact]
    public async Task Enqueue_NothingWhenNoChannel()
    {
        _mappings.Setup(m => m.GetGradebookTargetsAsync(5)).ReturnsAsync(new List<LtiContextMapping>());
        await Service().EnqueueAsync(ExamWithUniversity(push: false), new[] { Released(1, 3, 8) }, "released");
        _repo.Verify(r => r.AddRangeAsync(It.IsAny<IEnumerable<ExamGradeDelivery>>()), Times.Never);
    }

    [Fact]
    public async Task Rest_SignedPostWithGrade_MarkedSent()
    {
        var exam = ExamWithUniversity();
        var row = Row(11, "rest", 3, 1);
        Due(exam, new List<ExamAttempt> { Released(1, 3, 8) }, row);

        await Service().ProcessPendingAsync();

        Assert.Equal("sent", row.Status);
        var req = Assert.Single(_http.Requests);
        Assert.Equal("https://sis.uni.br/notas", req.Url);
        Assert.Equal("exam.grade_released", req.Headers["X-Tutoria-Event"]);
        Assert.Equal("tgd_11", req.Headers["X-Tutoria-Delivery"]);
        var secret = GradePush.DeriveSecret(ServerKey, 10, 1);
        Assert.Equal(GradePush.Sign(secret, long.Parse(req.Headers["X-Tutoria-Timestamp"]), req.Body),
            req.Headers["X-Tutoria-Signature"]);
        using var body = JsonDocument.Parse(req.Body);
        Assert.Equal("2024001", body.RootElement.GetProperty("student").GetProperty("matricula").GetString());
        Assert.Equal(8m, body.RootElement.GetProperty("grade").GetProperty("score").GetDecimal());
        Assert.Equal(80m, body.RootElement.GetProperty("grade").GetProperty("percent").GetDecimal());
    }

    [Fact]
    public async Task Rest_ServerError_RetriedLater()
    {
        var exam = ExamWithUniversity();
        var row = Row(12, "rest", 3, 1);
        Due(exam, new List<ExamAttempt> { Released(1, 3, 8) }, row);
        _http.Status = HttpStatusCode.InternalServerError;

        await Service().ProcessPendingAsync();

        Assert.Equal("pending", row.Status);
        Assert.Equal(1, row.AttemptCount);
        Assert.Equal(500, row.ResponseStatus);
        Assert.True(row.NextAttemptAt > DateTime.UtcNow);
    }

    [Fact]
    public async Task Rest_WithdrawnEvent_HasNoGrade()
    {
        var exam = ExamWithUniversity();
        var attempt = Released(1, 3, 8);
        attempt.ReleasedAt = null;
        attempt.ReviewStatus = "pending";
        var row = Row(13, "rest", 3, 1, evt: "withdrawn");
        Due(exam, new List<ExamAttempt> { attempt }, row);

        await Service().ProcessPendingAsync();

        var req = Assert.Single(_http.Requests);
        Assert.Equal("exam.grade_withdrawn", req.Headers["X-Tutoria-Event"]);
        using var body = JsonDocument.Parse(req.Body);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("grade").ValueKind);
    }

    [Fact]
    public async Task Rest_ReleasedButReopenedBeforeSending_IsSkipped()
    {
        var exam = ExamWithUniversity();
        var attempt = Released(1, 3, 8);
        attempt.ReleasedAt = null; // the professor reopened it before the job ran
        var row = Row(14, "rest", 3, 1, evt: "released");
        Due(exam, new List<ExamAttempt> { attempt }, row);

        await Service().ProcessPendingAsync();

        Assert.Equal("skipped", row.Status);
        Assert.Empty(_http.Requests);
    }

    [Fact]
    public async Task Lti_BestScoreToMatchedStudent_UnmatchedSkipped()
    {
        var exam = ExamWithUniversity(push: false);
        var mapping = new LtiContextMapping
        {
            Id = 9, ContextId = "c1", CourseId = 5, AgsLineItemsUrl = "https://lms/li",
            LtiRegistration = new LtiRegistration { Issuer = "i", ClientId = "c", AuthLoginUrl = "l", AuthTokenUrl = "t", KeySetUrl = "k" },
        };
        _mappings.Setup(m => m.GetWithRegistrationAsync(9)).ReturnsAsync(mapping);
        var session = new LtiGradeSession(mapping, "tok", true, true);
        _lti.Setup(l => l.OpenAsync(mapping)).ReturnsAsync(session);
        _lti.Setup(l => l.EnsureLineItemAsync(session, 7, "P1", 10)).ReturnsAsync("https://lms/li/1");
        _lti.Setup(l => l.GetMembersAsync(session)).ReturnsAsync(new List<LtiMember> { new("lms-ana", "2024001", null) });
        var matched = Row(21, "lti", 3, 1, mapping: 9);
        var unmatched = Row(22, "lti", 4, 2, mapping: 9);
        var low = Released(1, 3, 6);
        var high = Released(3, 3, 9);
        Due(exam, new List<ExamAttempt> { low, high, Released(2, 4, 7) }, matched, unmatched);

        await Service().ProcessPendingAsync();

        _lti.Verify(l => l.PostScoreAsync(session, "https://lms/li/1", "lms-ana", 9m, 10m), Times.Once);
        Assert.Equal("sent", matched.Status);
        Assert.Equal("skipped", unmatched.Status);
        Assert.Contains("não encontrado", unmatched.LastError);
    }

    [Fact]
    public async Task Lti_SetupProblem_FailsWithoutRetrying()
    {
        var exam = ExamWithUniversity(push: false);
        var mapping = new LtiContextMapping
        {
            Id = 9, ContextId = "c1", CourseId = 5, AgsLineItemsUrl = "https://lms/li",
            LtiRegistration = new LtiRegistration { Issuer = "i", ClientId = "c", AuthLoginUrl = "l", AuthTokenUrl = "t", KeySetUrl = "k" },
        };
        _mappings.Setup(m => m.GetWithRegistrationAsync(9)).ReturnsAsync(mapping);
        _lti.Setup(l => l.OpenAsync(mapping)).ThrowsAsync(new LtiGradeException("sem escopo", permanent: true));
        var row = Row(31, "lti", 3, 1, mapping: 9);
        Due(exam, new List<ExamAttempt> { Released(1, 3, 8) }, row);

        await Service().ProcessPendingAsync();

        Assert.Equal("failed", row.Status);
        Assert.Equal("sem escopo", row.LastError);
    }

    // ---------------- settings ----------------

    private (GradePushSettingsService, University) Settings(int universityId = 10, string? signingKey = ServerKey)
    {
        var university = new University { Id = universityId, Name = "Uni", Code = "U" };
        var universities = new Mock<IUniversityRepository>();
        universities.Setup(u => u.GetByIdAsync(universityId)).ReturnsAsync(university);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GradePush:SigningKey"] = signingKey,
            ["Jwt:SecretKey"] = "jwt-key-must-never-be-used-for-grade-push-0123456789",
        }).Build();
        return (new GradePushSettingsService(universities.Object, Mock.Of<IGradeDeliveryService>(),
            Mock.Of<IAuditLogService>(), config), university);
    }

    private static User Manager(int universityId) => new()
    {
        UserId = 2, Username = "m", Email = "m@x.com", FirstName = "M", LastName = "G", UserType = "manager", UniversityId = universityId,
    };

    [Fact]
    public async Task Settings_OtherInstitution_Refused()
    {
        var (service, _) = Settings();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetAsync(10, Manager(99)));
    }

    [Fact]
    public async Task Settings_EnableNeedsHttpsUrlAndSecret()
    {
        var (service, university) = Settings();
        await Assert.ThrowsAsync<ArgumentException>(() => service.UpdateAsync(10, "http://sis.uni.br", false, Manager(10)));
        await Assert.ThrowsAsync<ArgumentException>(() => service.UpdateAsync(10, "https://sis.uni.br", true, Manager(10)));

        var secret = await service.RotateSecretAsync(10, Manager(10));
        Assert.Equal(GradePush.DeriveSecret(ServerKey, 10, 1), secret);
        Assert.Equal(secret[^4..], university.GradePushSecretHint);

        var view = await service.UpdateAsync(10, "https://sis.uni.br/notas", true, Manager(10));
        Assert.True(view.Enabled);
        Assert.True(view.HasSecret);
    }

    [Fact]
    public async Task Settings_NoDedicatedSigningKey_RefusesWithoutFallingBackToJwt()
    {
        var (service, university) = Settings(signingKey: null);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RotateSecretAsync(10, Manager(10)));
        Assert.Equal(0, university.GradePushSecretVersion); // nothing changed
    }

    // ---------------- LTI tool key at rest ----------------

    [Fact]
    public void LtiKey_EncryptsBoundToKid()
    {
        var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        var stored = LtiKeyProtection.Encrypt("-----BEGIN PRIVATE KEY-----x", key, "kid-1");
        Assert.StartsWith("enc:v1:", stored);
        Assert.DoesNotContain("PRIVATE KEY", stored);
        Assert.Equal("-----BEGIN PRIVATE KEY-----x", LtiKeyProtection.Decrypt(stored, key, "kid-1"));
        // Moved to another row (other kid) or decrypted with another key: refused.
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => LtiKeyProtection.Decrypt(stored, key, "kid-2"));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(
            () => LtiKeyProtection.Decrypt(stored, System.Security.Cryptography.RandomNumberGenerator.GetBytes(32), "kid-1"));
        Assert.Null(LtiKeyProtection.ParseKey("too-short"));
    }

    [Fact]
    public async Task LtiKey_ServiceEncryptsExistingRowsOnlyWhenConfigured()
    {
        var row = new LtiToolKey { Kid = "k1", PrivateKeyPem = "-----BEGIN PRIVATE KEY-----plain", PublicKeyPem = "pub" };
        var repo = new Mock<ILtiToolKeyRepository>();
        repo.Setup(r => r.GetAllAsync()).ReturnsAsync(new List<LtiToolKey> { row });
        LtiKeyProtectionService Make(string? key) => new(repo.Object,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Lti:KeyEncryptionKey"] = key }).Build(),
            Mock.Of<ILogger<LtiKeyProtectionService>>());

        // Not configured: keeps working on the plain key.
        var off = Make(null);
        Assert.Equal(0, await off.EncryptExistingAsync());
        Assert.Equal("-----BEGIN PRIVATE KEY-----plain", off.Unprotect(row));

        // Configured: the row is encrypted once and still unprotects to the same PEM.
        var on = Make(Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
        Assert.Equal(1, await on.EncryptExistingAsync());
        Assert.StartsWith("enc:v1:", row.PrivateKeyPem);
        Assert.Equal("-----BEGIN PRIVATE KEY-----plain", on.Unprotect(row));
        Assert.Equal(0, await on.EncryptExistingAsync());

        // Encrypted but the key went missing: a clear error, never garbage.
        Assert.Throws<InvalidOperationException>(() => off.Unprotect(row));
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public List<(string Url, Dictionary<string, string> Headers, string Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value));
            Requests.Add((request.RequestUri!.ToString(), headers,
                request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(Status) { Content = new StringContent("{}") };
        }
    }
}
