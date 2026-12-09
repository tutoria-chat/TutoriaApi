using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

/// <summary>
/// Provas phase 3: sends released grades to the institution's REST endpoint and to the LMS
/// gradebook (LTI AGS) through the ExamGradeDeliveries outbox.
/// </summary>
public interface IGradeDeliveryService
{
    /// <summary>Queues the sends for these attempts (event "released" or "withdrawn"). Never throws: grades stay released.</summary>
    Task EnqueueAsync(Exam exam, IReadOnlyCollection<ExamAttempt> attempts, string eventName);

    /// <summary>Hangfire, every minute: sends what is due, with retries.</summary>
    Task ProcessPendingAsync();

    /// <summary>The sends of one exam plus which channels it has (for the dashboard).</summary>
    Task<GradeDeliveryOverview> GetOverviewAsync(Exam exam);

    /// <summary>Puts this exam's failed sends back in the queue. Returns how many.</summary>
    Task<int> RetryFailedAsync(int examId);

    /// <summary>Sends a signed "test" event to the institution's endpoint right away.</summary>
    Task<GradePushTestResult> SendTestAsync(University university);
}

public interface IGradeDeliveryRepository
{
    Task AddRangeAsync(IEnumerable<ExamGradeDelivery> deliveries);
    Task<bool> HasPendingAsync(int examId, int studentId, string channel, int? mappingId);
    Task<List<ExamGradeDelivery>> GetDueAsync(DateTime now, int limit);
    /// <summary>Takes a due row for this run (pushes NextAttemptAt ahead) so two servers never send it twice.</summary>
    Task<bool> TryClaimAsync(long id, DateTime now, DateTime claimUntil);
    Task<List<ExamGradeDelivery>> GetByExamAsync(int examId, int limit);
    Task<int> ResetFailedAsync(int examId, DateTime now);
    Task SaveChangesAsync();
}

/// <summary>The institution's "Avançado" REST settings (super admin or that institution's admins).</summary>
public interface IGradePushSettingsService
{
    Task<GradePushSettingsView> GetAsync(int universityId, User currentUser);
    Task<GradePushSettingsView> UpdateAsync(int universityId, string? url, bool enabled, User currentUser);
    /// <summary>New secret (the old one stops working). Returned only here, never again.</summary>
    Task<string> RotateSecretAsync(int universityId, User currentUser);
    Task<GradePushTestResult> SendTestAsync(int universityId, User currentUser);
}

/// <summary>LTI AGS + NRPS calls into the LMS.</summary>
public interface ILtiGradeService
{
    Task<LtiGradeSession> OpenAsync(LtiContextMapping mapping);
    Task<string> EnsureLineItemAsync(LtiGradeSession session, int examId, string label, decimal maxScore);
    Task<List<LtiMember>> GetMembersAsync(LtiGradeSession session);
    /// <summary>score null = take the grade out of the gradebook (correction reopened).</summary>
    Task PostScoreAsync(LtiGradeSession session, string lineItemUrl, string userId, decimal? score, decimal maxScore);
}

public record LtiGradeSession(LtiContextMapping Mapping, string Token, bool CanManageLineItems, bool CanReadRoster);

public record LtiMember(string UserId, string? SourcedId, string? Email);

public class LtiGradeException : Exception
{
    public int? Status { get; }
    /// <summary>A setup problem retrying won't fix (missing scope, no roster): fail now, a person resends after fixing.</summary>
    public bool Permanent { get; }

    public LtiGradeException(string message, int? status = null, bool permanent = false) : base(message)
    {
        Status = status;
        Permanent = permanent || status is 401 or 403 or 404;
    }
}

public record GradePushSettingsView(int UniversityId, string? Url, bool Enabled, bool HasSecret, string? SecretHint);

public record GradePushTestResult(bool Ok, int? Status, string? Error);

public record GradeDeliveryView(
    long Id, string Channel, string Event, int StudentId, string StudentName, string? Matricula, int? AttemptId,
    string? Target, string Status, int AttemptCount, string? LastError, int? ResponseStatus,
    DateTime? DeliveredAt, DateTime NextAttemptAt, DateTime CreatedAt);

public record GradeDeliveryOverview(
    bool RestEnabled, List<string> LtiTargets, List<GradeDeliveryView> Deliveries,
    int Pending, int Sent, int Failed, int Skipped);
