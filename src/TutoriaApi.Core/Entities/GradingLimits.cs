namespace TutoriaApi.Core.Entities;

/// <summary>
/// One answer already sent to the AI for a quiz: SHA-256 of (attempt id, slot, answer text).
/// Lets the API tell a re-analysis (answers seen before) from new answers, without
/// trusting the plugin and without storing the answer itself.
/// </summary>
public class GradingAnswerFingerprint
{
    public long Id { get; set; }
    public int CourseId { get; set; }
    public int ExternalQuizId { get; set; }
    public required string Hash { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Extra re-analyses for one quiz, granted by Tutoria staff (super admin) and charged to the
/// institution. Kept as the billing record: who granted, how many, for how much, and why.
/// </summary>
public class GradingExtraAllowance : BaseEntity
{
    public int UniversityId { get; set; }
    public int ExternalCourseId { get; set; }
    public int ExternalQuizId { get; set; }
    public int ExtraReanalyses { get; set; }
    public decimal PriceBRL { get; set; }
    public string? Note { get; set; }
    public int GrantedByUserId { get; set; }
}
