using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

/// <summary>The outcome of checking a grading payload against the quiz's limits.</summary>
public record GradingRunCheck(
    int? ExternalQuizId,
    bool IsReanalysis,
    int NewAnswers,
    int RepeatedAnswers,
    IReadOnlyList<string> NewHashes);

/// <summary>Re-analysis usage of one quiz.</summary>
public record GradingQuizUsage(
    int ExternalCourseId,
    int ExternalQuizId,
    string? CourseName,
    int Runs,
    int ReanalysesToday,
    int ReanalysesTotal,
    int DailyLimit,
    int TotalLimit,
    int ExtraGranted,
    int AnalysedAnswers,
    DateTime? LastRunAt,
    DateTime? NextDailySlotAt);

/// <summary>Everything the dashboard shows about an institution's re-analysis limits.</summary>
public record GradingLimitsOverview(
    int DailyLimit,
    int TotalLimit,
    IReadOnlyList<GradingQuizUsage> Quizzes,
    IReadOnlyList<GradingExtraAllowance> Extras);

/// <summary>Thrown when a re-analysis would go over the institution's limits (HTTP 429).</summary>
public class GradingLimitExceededException : Exception
{
    public GradingLimitExceededException(string message) : base(message) { }
}

public interface IGradingLimitService
{
    /// <summary>Fingerprint the payload's answers and enforce the limits when it is a re-analysis.
    /// Throws <see cref="GradingLimitExceededException"/> when over a limit.</summary>
    Task<GradingRunCheck> CheckAsync(University university, int courseId, int externalCourseId, byte[] payload);

    /// <summary>Remember the new answers once the job was created.</summary>
    Task RecordAsync(int courseId, GradingRunCheck check);

    /// <summary>Usage of one quiz. Throws KeyNotFoundException when the university does not exist.</summary>
    Task<GradingQuizUsage> GetQuizUsageAsync(int universityId, int externalCourseId, int externalQuizId);

    /// <summary>Limits, usage per quiz and extras of a university (super admin view).</summary>
    Task<GradingLimitsOverview> GetOverviewAsync(int universityId);

    Task<IReadOnlyList<GradingExtraAllowance>> GetExtrasAsync(int universityId);

    Task<GradingExtraAllowance> GrantExtraAsync(int universityId, int externalCourseId, int externalQuizId,
        int extra, decimal priceBRL, string? note, int grantedByUserId);

    Task<bool> DeleteExtraAsync(int universityId, int extraId);

    Task SetLimitsAsync(int universityId, int daily, int total);
}
