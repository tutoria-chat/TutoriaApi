using System.ComponentModel.DataAnnotations;
using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Web.API.DTOs;

public record CorrectionLimitsDto(int PerDay, int Total);

public record CorrectionBalanceDto(int ContractId, int Included, int TopUps, int Used, int Left)
{
    public static CorrectionBalanceDto? From(CorrectionBalance? b)
        => b == null ? null : new(b.ContractId, b.Included, b.TopUps, b.Used, b.Left);
}

public record CorrectionQuizDto(string Source, string QuizKey, int? CourseId, string? CourseName, string? QuizRef,
    int Tests, int UnitsUsed, int TestsAtLimit, DateTime? LastAnalysedAt);

public record CorrectionOverviewDto(string? PricingMode, CorrectionLimitsDto Limits, CorrectionBalanceDto? Balance,
    List<CorrectionQuizDto> Quizzes)
{
    public static CorrectionOverviewDto From(CorrectionOverview o) => new(
        o.PricingMode,
        new CorrectionLimitsDto(o.Limits.PerDay, o.Limits.Total),
        CorrectionBalanceDto.From(o.Balance),
        o.Quizzes.Select(q => new CorrectionQuizDto(q.Source, q.QuizKey, q.CourseId, q.CourseName, q.QuizRef, q.Tests,
            q.UnitsUsed, q.TestsAtLimit, q.LastAnalysedAt)).ToList());
}

public record CorrectionTestDto(string AttemptKey, string? Student, int AnalysesToday, int AnalysesTotal,
    bool UnitConsumed, DateTime? LastAnalysedAt, DateTime? AvailableAt, bool AtLimit, int ResetCount, DateTime? LastResetAt);

public record CorrectionTestsDto(string? PricingMode, CorrectionLimitsDto Limits, CorrectionBalanceDto? Balance,
    List<CorrectionTestDto> Tests)
{
    public static CorrectionTestsDto From(QuizCorrectionUsage u) => new(
        u.PricingMode,
        new CorrectionLimitsDto(u.Limits.PerDay, u.Limits.Total),
        CorrectionBalanceDto.From(u.Balance),
        u.Tests.Select(t => new CorrectionTestDto(t.AttemptKey, t.Student, t.AnalysesToday, t.AnalysesTotal,
            t.UnitConsumed, t.LastAnalysedAt, t.AvailableAt,
            t.AnalysesTotal >= u.Limits.Total || t.AnalysesToday >= u.Limits.PerDay,
            t.ResetCount, t.LastResetAt)).ToList());
}

public class ResetCorrectionsRequest
{
    [Required, RegularExpression("^(moodle|dashboard|provas)$")]
    public string Source { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string QuizKey { get; set; } = string.Empty;

    /// <summary>One student test; null = every test of the quiz/exam.</summary>
    [MaxLength(100)]
    public string? AttemptKey { get; set; }

    [Required, MinLength(5), MaxLength(500)]
    public string Reason { get; set; } = string.Empty;
}
