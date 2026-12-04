using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

/// <summary>A grading job's timestamp and whether it counted as a re-analysis.</summary>
public record GradingJobStamp(DateTime? CreatedAt, bool CountsTowardLimit);

/// <summary>A quiz that has grading jobs, with its course.</summary>
public record GradingQuizRef(int CourseId, int? ExternalCourseId, string CourseName, int ExternalQuizId);

/// <summary>Data access for AI grading re-analysis limits.</summary>
public interface IGradingLimitRepository
{
    Task<List<string>> GetSeenHashesAsync(int courseId, int externalQuizId, IReadOnlyCollection<string> hashes);
    Task AddFingerprintsAsync(int courseId, int externalQuizId, IEnumerable<string> hashes);
    Task<int> CountFingerprintsAsync(int courseId, int externalQuizId);
    /// <summary>Non-failed jobs of the quiz.</summary>
    Task<List<GradingJobStamp>> GetQuizJobsAsync(int courseId, int externalQuizId);
    Task<int?> GetCourseIdAsync(int universityId, int externalCourseId);
    Task<List<GradingQuizRef>> GetUniversityQuizzesAsync(int universityId);
    Task<int> SumExtrasAsync(int universityId, int externalCourseId, int externalQuizId);
    Task<List<GradingExtraAllowance>> GetExtrasAsync(int universityId);
    Task<GradingExtraAllowance> AddExtraAsync(GradingExtraAllowance extra);
    Task<bool> DeleteExtraAsync(int universityId, int extraId);
    /// <summary>Rows affected (0 = university not found).</summary>
    Task<int> SetLimitsAsync(int universityId, int daily, int total);
}
