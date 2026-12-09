using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;

namespace TutoriaApi.Infrastructure.Services;

/// <summary>
/// Provas phase 3: released grades leave Tutoria through an outbox (ExamGradeDeliveries).
/// - "rest": the institution's own https endpoint (University.GradePushUrl), one signed POST per
///   attempt ("exam.grade_released" / "exam.grade_withdrawn").
/// - "lti": the LMS gradebook of every LMS course linked to the Tutoria course whose platform
///   offers AGS; the student's best released score goes to one column per exam.
/// Releasing never waits on these: rows are sent by <see cref="ProcessPendingAsync"/> (Hangfire,
/// every minute) with retries (<see cref="GradeDeliveryRules.Backoff"/>).
/// </summary>
public class GradeDeliveryService : IGradeDeliveryService
{
    /// <summary>Named HttpClient that refuses private/internal addresses and redirects (Program.cs).</summary>
    public const string HttpClientName = "GradeDelivery";
    private const int BatchSize = 100;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IGradeDeliveryRepository _deliveries;
    private readonly IExamRepository _exams;
    private readonly ILtiContextMappingRepository _mappings;
    private readonly ILtiGradeService _lti;
    private readonly IHttpClientFactory _http;
    private readonly IConfiguration _config;
    private readonly ILogger<GradeDeliveryService> _logger;

    public GradeDeliveryService(IGradeDeliveryRepository deliveries, IExamRepository exams,
        ILtiContextMappingRepository mappings, ILtiGradeService lti, IHttpClientFactory http,
        IConfiguration config, ILogger<GradeDeliveryService> logger)
    {
        _deliveries = deliveries;
        _exams = exams;
        _mappings = mappings;
        _lti = lti;
        _http = http;
        _config = config;
        _logger = logger;
    }

    // ---------------- queueing ----------------

    public async Task EnqueueAsync(Exam exam, IReadOnlyCollection<ExamAttempt> attempts, string eventName)
    {
        if (attempts.Count == 0) return;
        try
        {
            var university = exam.Course.University;
            var now = DateTime.UtcNow;
            var rows = new List<ExamGradeDelivery>();

            if (RestReady(university))
            {
                rows.AddRange(attempts.Select(a => NewRow(exam.Id, a.StudentId, a.Id, GradeDeliveryRules.ChannelRest, null, eventName, now)));
            }

            var targets = await _mappings.GetGradebookTargetsAsync(exam.CourseId);
            foreach (var target in targets)
            {
                foreach (var studentId in attempts.Select(a => a.StudentId).Distinct())
                {
                    // One pending send per student and LMS course is enough: it sends the best
                    // released score at send time.
                    if (await _deliveries.HasPendingAsync(exam.Id, studentId, GradeDeliveryRules.ChannelLti, target.Id)) continue;
                    var attemptId = attempts.First(a => a.StudentId == studentId).Id;
                    rows.Add(NewRow(exam.Id, studentId, attemptId, GradeDeliveryRules.ChannelLti, target.Id, eventName, now));
                }
            }

            if (rows.Count > 0)
            {
                await _deliveries.AddRangeAsync(rows);
                _logger.LogInformation("Queued {Count} grade deliveries for exam {ExamId} ({Event})", rows.Count, exam.Id, eventName);
            }
        }
        catch (Exception ex)
        {
            // The grades are released anyway; a missing queue row can be recreated by resending.
            _logger.LogError(ex, "Could not queue grade deliveries for exam {ExamId}", exam.Id);
        }
    }

    private static ExamGradeDelivery NewRow(int examId, int studentId, int? attemptId, string channel, int? mappingId,
        string eventName, DateTime now) => new()
    {
        ExamId = examId,
        StudentId = studentId,
        AttemptId = attemptId,
        Channel = channel,
        LtiContextMappingId = mappingId,
        Event = eventName,
        Status = GradeDeliveryRules.StatusPending,
        NextAttemptAt = now,
        CreatedAt = now,
        UpdatedAt = now,
    };

    private static bool RestReady(University? u)
        => u != null && u.GradePushEnabled && !string.IsNullOrEmpty(u.GradePushUrl) && u.GradePushSecretVersion > 0;

    // ---------------- sending ----------------

    public async Task ProcessPendingAsync()
    {
        var now = DateTime.UtcNow;
        var due = await _deliveries.GetDueAsync(now, BatchSize);
        if (due.Count == 0) return;

        var claimed = new List<ExamGradeDelivery>();
        foreach (var d in due)
        {
            if (await _deliveries.TryClaimAsync(d.Id, now, now.AddMinutes(10))) claimed.Add(d);
        }
        if (claimed.Count == 0) return;

        foreach (var examGroup in claimed.GroupBy(d => d.ExamId))
        {
            var exam = await _exams.GetDetailAsync(examGroup.Key);
            if (exam == null)
            {
                foreach (var d in examGroup) Finish(d, GradeDeliveryRules.StatusSkipped, null, "Prova removida.");
                continue;
            }
            var attempts = await _exams.GetAttemptsWithStudentAsync(exam.Id);
            var matriculas = await _exams.GetMatriculasAsync(exam.Course.UniversityId,
                examGroup.Select(d => d.StudentId).Distinct().ToList());

            foreach (var d in examGroup.Where(d => d.Channel == GradeDeliveryRules.ChannelRest))
            {
                await SendRestAsync(d, exam, attempts, matriculas);
            }
            foreach (var target in examGroup.Where(d => d.Channel == GradeDeliveryRules.ChannelLti).GroupBy(d => d.LtiContextMappingId))
            {
                await SendLtiAsync(target.ToList(), target.Key, exam, attempts, matriculas);
            }
        }

        // Each row is reloaded by GetDueAsync, so the context tracks them: one save for the batch.
        await _deliveries.SaveChangesAsync();
    }

    private async Task SendRestAsync(ExamGradeDelivery d, Exam exam, List<ExamAttempt> attempts,
        Dictionary<int, string?> matriculas)
    {
        var university = exam.Course.University;
        if (!RestReady(university))
        {
            Finish(d, GradeDeliveryRules.StatusSkipped, null, "Integração REST desligada.");
            return;
        }
        var attempt = attempts.FirstOrDefault(a => a.Id == d.AttemptId);
        if (attempt == null)
        {
            Finish(d, GradeDeliveryRules.StatusSkipped, null, "Tentativa não existe mais.");
            return;
        }
        // Reopened before this send went out: the "withdrawn" queued by the reopen tells the
        // institution; sending a "released" with no grade would only confuse it.
        if (d.Event == GradeDeliveryRules.EventReleased && attempt.ReleasedAt == null)
        {
            Finish(d, GradeDeliveryRules.StatusSkipped, null, "A correção foi reaberta antes do envio.");
            return;
        }

        var payload = BuildRestPayload(d, exam, attempt, matriculas.GetValueOrDefault(attempt.StudentId));
        var (status, error) = await PostSignedAsync(university!, $"exam.grade_{d.Event}", $"tgd_{d.Id}", payload);
        if (error == null) Finish(d, GradeDeliveryRules.StatusSent, status, null);
        else Fail(d, status, error, permanent: false);
    }

    /// <summary>The JSON the institution receives (public for the tests and the docs).</summary>
    public static object BuildRestPayload(ExamGradeDelivery d, Exam exam, ExamAttempt attempt, string? matricula)
    {
        var released = d.Event == GradeDeliveryRules.EventReleased && attempt.ReleasedAt != null && attempt.FinalScore != null;
        var max = attempt.MaxScore ?? exam.Questions.Sum(q => q.Points);
        return new
        {
            @event = $"exam.grade_{d.Event}",
            deliveryId = $"tgd_{d.Id}",
            occurredAt = d.CreatedAt,
            institution = new { id = exam.Course.UniversityId },
            course = new { id = exam.CourseId, code = exam.Course.Code, name = exam.Course.Name },
            exam = new { id = exam.Id, title = exam.Title },
            // Data minimisation: the matrícula identifies the student; the name only when there is none.
            student = new
            {
                matricula,
                name = !string.IsNullOrWhiteSpace(matricula) || attempt.Student == null
                    ? null : $"{attempt.Student.FirstName} {attempt.Student.LastName}".Trim(),
            },
            attempt = new { id = attempt.Id, number = attempt.AttemptNumber, submittedAt = attempt.SubmittedAt },
            grade = released
                ? new
                {
                    score = attempt.FinalScore,
                    maxScore = max,
                    percent = max > 0 ? Math.Round(attempt.FinalScore!.Value / max * 100, 2) : (decimal?)null,
                    releasedAt = attempt.ReleasedAt,
                }
                : null,
        };
    }

    private async Task SendLtiAsync(List<ExamGradeDelivery> rows, int? mappingId, Exam exam,
        List<ExamAttempt> attempts, Dictionary<int, string?> matriculas)
    {
        var mapping = mappingId == null ? null : await _mappings.GetWithRegistrationAsync(mappingId.Value);
        if (mapping == null || mapping.CourseId != exam.CourseId || string.IsNullOrEmpty(mapping.AgsLineItemsUrl))
        {
            foreach (var d in rows) Finish(d, GradeDeliveryRules.StatusSkipped, null, "A disciplina do AVA não está mais ligada a esta disciplina.");
            return;
        }

        LtiGradeSession session;
        string lineItem;
        List<LtiMember> members;
        var max = exam.Questions.Sum(q => q.Points);
        try
        {
            session = await _lti.OpenAsync(mapping);
            lineItem = await _lti.EnsureLineItemAsync(session, exam.Id, exam.Title, max > 0 ? max : 10);
            members = await _lti.GetMembersAsync(session);
        }
        catch (Exception ex)
        {
            var lti = ex as LtiGradeException;
            foreach (var d in rows) Fail(d, lti?.Status, ex.Message, lti?.Permanent == true);
            _logger.LogWarning(ex, "LTI gradebook unavailable for exam {ExamId}, mapping {MappingId}", exam.Id, mapping.Id);
            return;
        }

        foreach (var d in rows)
        {
            var member = MatchMember(members, matriculas.GetValueOrDefault(d.StudentId),
                attempts.FirstOrDefault(a => a.StudentId == d.StudentId)?.Student?.Email);
            if (member == null)
            {
                Finish(d, GradeDeliveryRules.StatusSkipped, null, "Aluno não encontrado na disciplina do AVA (matrícula/e-mail).");
                continue;
            }
            var best = BestReleased(attempts, d.StudentId);
            try
            {
                await _lti.PostScoreAsync(session, lineItem, member.UserId, best?.FinalScore,
                    best?.MaxScore ?? (max > 0 ? max : 10));
                Finish(d, GradeDeliveryRules.StatusSent, 200, null);
            }
            catch (Exception ex)
            {
                var lti = ex as LtiGradeException;
                Fail(d, lti?.Status, ex.Message, lti?.Permanent == true);
            }
        }
    }

    /// <summary>The student's highest released score (the LMS keeps one grade per student and exam).</summary>
    public static ExamAttempt? BestReleased(IEnumerable<ExamAttempt> attempts, int studentId)
        => attempts.Where(a => a.StudentId == studentId && a.ReleasedAt != null && a.FinalScore != null)
            .OrderByDescending(a => a.FinalScore).ThenByDescending(a => a.ReleasedAt)
            .FirstOrDefault();

    /// <summary>LMS member of a Tutoria student: the matrícula (Moodle idnumber = lis_person_sourcedid), else the e-mail.</summary>
    public static LtiMember? MatchMember(IEnumerable<LtiMember> members, string? matricula, string? email)
    {
        var list = members.ToList();
        if (!string.IsNullOrWhiteSpace(matricula))
        {
            var byId = list.FirstOrDefault(m => string.Equals(m.SourcedId?.Trim(), matricula.Trim(), StringComparison.OrdinalIgnoreCase));
            if (byId != null) return byId;
        }
        if (!string.IsNullOrWhiteSpace(email))
        {
            return list.FirstOrDefault(m => string.Equals(m.Email?.Trim(), email.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        return null;
    }

    private static void Finish(ExamGradeDelivery d, string status, int? responseStatus, string? note)
    {
        var now = DateTime.UtcNow;
        d.Status = status;
        d.AttemptCount++;
        d.ResponseStatus = responseStatus;
        d.LastError = note == null ? null : GradeDeliveryRules.Truncate(note, 1000);
        if (status == GradeDeliveryRules.StatusSent) d.DeliveredAt = now;
        d.UpdatedAt = now;
    }

    private static void Fail(ExamGradeDelivery d, int? responseStatus, string error, bool permanent)
    {
        var now = DateTime.UtcNow;
        d.AttemptCount++;
        d.ResponseStatus = responseStatus;
        d.LastError = GradeDeliveryRules.Truncate(error, 1000);
        d.UpdatedAt = now;
        var next = permanent ? null : GradeDeliveryRules.NextRetryAt(d.AttemptCount, now);
        if (next == null) d.Status = GradeDeliveryRules.StatusFailed;
        else d.NextAttemptAt = next.Value;
    }

    // ---------------- REST ----------------

    public async Task<GradePushTestResult> SendTestAsync(University university)
    {
        if (string.IsNullOrEmpty(university.GradePushUrl) || university.GradePushSecretVersion <= 0)
            return new GradePushTestResult(false, null, "Configure a URL e gere o segredo antes do teste.");
        var (status, error) = await PostSignedAsync(university, "test", $"tgt_{Guid.NewGuid():N}", new
        {
            @event = "test",
            occurredAt = DateTime.UtcNow,
            institution = new { id = university.Id },
            message = "Teste da integração de notas da Tutoria.",
        });
        return new GradePushTestResult(error == null, status, error);
    }

    private async Task<(int? Status, string? Error)> PostSignedAsync(University university, string eventName,
        string deliveryId, object payload)
    {
        var invalid = GradePush.ValidateUrl(university.GradePushUrl);
        if (invalid != null) return (null, invalid);

        var body = JsonSerializer.Serialize(payload, Json);
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string secret;
        try
        {
            secret = GradePush.DeriveSecret(SigningKey(), university.Id, university.GradePushSecretVersion);
        }
        catch (InvalidOperationException ex)
        {
            return (null, ex.Message);
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, university.GradePushUrl)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("X-Tutoria-Event", eventName);
        req.Headers.Add("X-Tutoria-Delivery", deliveryId);
        req.Headers.Add("X-Tutoria-Timestamp", timestamp.ToString());
        req.Headers.Add("X-Tutoria-Signature", GradePush.Sign(secret, timestamp, body));
        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("Tutoria-Grades", "1.0"));

        try
        {
            var client = _http.CreateClient(HttpClientName);
            using var response = await client.SendAsync(req);
            var status = (int)response.StatusCode;
            if (response.IsSuccessStatusCode) return (status, null);
            var text = await response.Content.ReadAsStringAsync();
            return (status, $"O sistema da instituição respondeu {status}: {GradeDeliveryRules.Truncate(text, 300)}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return (null, $"Não foi possível conectar: {GradeDeliveryRules.Truncate(ex.Message, 300)}");
        }
    }

    internal string SigningKey() => GradePushSettingsService.SigningKey(_config);

    // ---------------- dashboard ----------------

    public async Task<GradeDeliveryOverview> GetOverviewAsync(Exam exam)
    {
        var rows = await _deliveries.GetByExamAsync(exam.Id, 500);
        var targets = await _mappings.GetGradebookTargetsAsync(exam.CourseId);
        var names = await _exams.GetUserNamesAsync(rows.Select(r => r.StudentId).Distinct().ToList());
        var matriculas = await _exams.GetMatriculasAsync(exam.Course.UniversityId, rows.Select(r => r.StudentId).Distinct().ToList());
        var targetNames = targets.ToDictionary(t => t.Id, TargetName);

        var views = rows.Select(r => new GradeDeliveryView(
            r.Id, r.Channel, r.Event, r.StudentId, names.GetValueOrDefault(r.StudentId) ?? $"#{r.StudentId}",
            matriculas.GetValueOrDefault(r.StudentId), r.AttemptId,
            r.LtiContextMappingId is { } m ? targetNames.GetValueOrDefault(m) ?? $"AVA #{m}" : null,
            r.Status, r.AttemptCount, r.LastError, r.ResponseStatus, r.DeliveredAt, r.NextAttemptAt, r.CreatedAt)).ToList();

        return new GradeDeliveryOverview(
            RestReady(exam.Course.University), targets.Select(TargetName).ToList(), views,
            rows.Count(r => r.Status == GradeDeliveryRules.StatusPending),
            rows.Count(r => r.Status == GradeDeliveryRules.StatusSent),
            rows.Count(r => r.Status == GradeDeliveryRules.StatusFailed),
            rows.Count(r => r.Status == GradeDeliveryRules.StatusSkipped));
    }

    private static string TargetName(LtiContextMapping m)
        => $"{m.LtiRegistration?.Name ?? "AVA"} · {m.ContextTitle ?? m.ContextLabel ?? m.ContextId}";

    public Task<int> RetryFailedAsync(int examId) => _deliveries.ResetFailedAsync(examId, DateTime.UtcNow);
}
