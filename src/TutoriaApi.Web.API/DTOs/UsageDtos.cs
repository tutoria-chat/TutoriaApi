using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Web.API.DTOs;

/// <summary>The institution's usage (pricing v3): no formula, no percentages, no AI costs.</summary>
public record UniversityUsageDto(
    int UniversityId,
    string? PricingMode,
    UsageContractDto? Contract,
    UsageChatDto Chat,
    UsageCorrectionsDto Corrections,
    IReadOnlyList<string> Alerts)
{
    public static UniversityUsageDto From(UniversityUsageView v) => new(
        v.UniversityId,
        v.PricingMode,
        v.Contract == null ? null : new UsageContractDto(v.Contract.StartsAt, v.Contract.EndsAt, v.Contract.LengthMonths,
            v.Contract.Students.ChatOnly, v.Contract.Students.Both, v.Contract.Students.GradingOnly,
            v.Contract.Prices.ChatOnly, v.Contract.Prices.Both, v.Contract.Prices.GradingOnly, v.Contract.MonthlyTotal),
        new UsageChatDto(v.Chat.Month.ToString("yyyy-MM"), v.Chat.DailyLimit, v.Chat.MessageLimitPerStudent, v.Chat.CapScope,
            v.Chat.StudentsUsing, v.Chat.StudentsContracted, v.Chat.StudentsAtLimit, v.Chat.PoolSize, v.Chat.PoolUsed,
            v.Chat.RenewsOn.ToString("yyyy-MM-dd")),
        new UsageCorrectionsDto(new CorrectionLimitsDto(v.Corrections.Limits.PerDay, v.Corrections.Limits.Total),
            v.Corrections.MaxOpenQuestions,
            v.Corrections.Balance == null ? null : new UsageBalanceDto(
                v.Corrections.Balance.Included + v.Corrections.Balance.TopUps, v.Corrections.Balance.Used, v.Corrections.Balance.Left),
            v.Corrections.RunOutDate?.ToString("yyyy-MM-dd"), v.Corrections.RunsOutAfterEnd),
        v.Alerts);
}

public record UsageContractDto(DateTime StartsAt, DateTime EndsAt, int LengthMonths, int ChatOnlyStudents, int BothStudents,
    int GradingOnlyStudents, decimal PriceChatOnly, decimal PriceBoth, decimal PriceGradingOnly, decimal MonthlyTotal);

public record UsageChatDto(string Month, int DailyLimit, int? MessageLimitPerStudent, string? CapScope, int StudentsUsing,
    int? StudentsContracted, int? StudentsAtLimit, int? PoolSize, int? PoolUsed, string RenewsOn);

/// <summary>Corrections in the contract (included + top-ups), used and left.</summary>
public record UsageBalanceDto(int Total, int Used, int Left);

public record UsageCorrectionsDto(CorrectionLimitsDto Limits, int MaxOpenQuestions, UsageBalanceDto? Balance,
    string? RunOutDate, bool RunsOutAfterEnd);
