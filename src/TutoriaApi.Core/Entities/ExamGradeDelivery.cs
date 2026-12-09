namespace TutoriaApi.Core.Entities;

/// <summary>
/// One send of a Provas grade to an outside system, kept as an outbox: releasing (or reopening)
/// a grade adds rows, a Hangfire job sends them with retries (<see cref="Utilities.GradeDeliveryRules"/>).
/// Channel "rest" = the institution's own endpoint (one row per attempt); "lti" = the LMS gradebook
/// through LTI AGS (one row per student and LMS course; the student's best released score is sent).
/// </summary>
public class ExamGradeDelivery
{
    public long Id { get; set; }
    public int ExamId { get; set; }
    public Exam Exam { get; set; } = null!;
    public int StudentId { get; set; }
    public int? AttemptId { get; set; }
    public required string Channel { get; set; }
    /// <summary>For "lti": the LtiContextMapping (LMS course) the grade goes to.</summary>
    public int? LtiContextMappingId { get; set; }
    /// <summary>"released" or "withdrawn" (the professor reopened a released correction).</summary>
    public required string Event { get; set; }
    public string Status { get; set; } = Utilities.GradeDeliveryRules.StatusPending;
    public int AttemptCount { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public string? LastError { get; set; }
    public int? ResponseStatus { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
