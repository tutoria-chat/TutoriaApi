using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Pricing;

namespace TutoriaApi.Core.Interfaces;

/// <summary>Corrections included in an active Licensed contract and what is left.</summary>
public record CorrectionBalance(int ContractId, int Included, int TopUps, int Used, int Left);

/// <summary>A test the request did not send to the AI, as the plugin and the dashboard show it.</summary>
public record SkippedTestView(string AttemptKey, string Student, string Reason, DateTime? AvailableAt);

/// <summary>What one grading request did with the corrections (shown to the professor).</summary>
public record CorrectionRunSummary(
    int TestsAnalysed,
    int NewCorrections,
    int Regrades,
    int AnswersOverQuestionLimit,
    IReadOnlyList<SkippedTestView> Skipped,
    int? BalanceLeft);

/// <summary>A checked request, ready to store: the payload for the worker and what to record once the job exists.</summary>
public record CorrectionRunPreparation(
    int UniversityId,
    string Source,
    int? ContractId,
    CorrectionPlan Plan,
    byte[] Payload,
    CorrectionRunSummary Summary,
    IReadOnlyDictionary<(string QuizKey, string AttemptKey), CorrectionLedger> Ledgers,
    /// <summary>Analyses per answer key since the last reset, per test (to update the test's count).</summary>
    IReadOnlyDictionary<(string QuizKey, string AttemptKey), IReadOnlyDictionary<string, int>> CountsSinceReset);

/// <summary>Usage of one student's test.</summary>
public record TestCorrectionUsage(
    long LedgerId,
    string QuizKey,
    string AttemptKey,
    string? Student,
    int AnalysesToday,
    int AnalysesTotal,
    bool UnitConsumed,
    DateTime? LastAnalysedAt,
    DateTime? AvailableAt,
    int ResetCount,
    DateTime? LastResetAt);

/// <summary>A quiz (Moodle/dashboard) or exam (Provas) with corrections.</summary>
public record QuizCorrectionSummary(string Source, string QuizKey, int? CourseId, string? CourseName, string? QuizRef,
    int Tests, int UnitsUsed, int TestsAtLimit, DateTime? LastAnalysedAt);

public record CorrectionOverview(
    string? PricingMode,
    CorrectionLimits Limits,
    CorrectionBalance? Balance,
    IReadOnlyList<QuizCorrectionSummary> Quizzes);

public record QuizCorrectionUsage(
    string? PricingMode,
    CorrectionLimits Limits,
    CorrectionBalance? Balance,
    IReadOnlyList<TestCorrectionUsage> Tests);

/// <summary>
/// Corrections (pricing v3): 1 correction = one student's whole test. Checks a grading request against the
/// per-test attempt limits and the Licensed balance, records the analyses, and lets super admins reset tests.
/// </summary>
public interface ICorrectionService
{
    /// <summary>Checks a grading payload (Moodle or dashboard) and returns the payload the worker gets.
    /// Throws <see cref="Exceptions.PricingRuleException"/> 429 (correction_attempt_limit |
    /// correction_allowance_exhausted) when no test can be analysed.</summary>
    Task<CorrectionRunPreparation> PrepareAsync(int universityId, int courseId, string source, byte[] payload);

    /// <summary>Writes the analyses of a prepared request under the job that will run it.</summary>
    Task RecordAsync(CorrectionRunPreparation prepared, string requestRef, int? requestedByUserId);

    Task<CorrectionLimits> GetLimitsAsync(int universityId);

    Task<CorrectionOverview> GetOverviewAsync(int universityId);

    Task<QuizCorrectionUsage> GetQuizUsageAsync(int universityId, string? source, string? quizKey);

    /// <summary>Usage of one Moodle quiz (external API). KeyNotFoundException when the university does not exist.</summary>
    Task<QuizCorrectionUsage> GetExternalQuizUsageAsync(int universityId, int externalCourseId, int quizCmid);

    /// <summary>Super admin: start a test's (or a whole quiz's) attempt count again. Audit-logged.
    /// Returns the tests reset.</summary>
    Task<int> ResetAsync(int universityId, string source, string quizKey, string? attemptKey, string reason, User currentUser);
}
