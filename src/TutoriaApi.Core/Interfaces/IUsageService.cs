using TutoriaApi.Core.Pricing;

namespace TutoriaApi.Core.Interfaces;

public record UsageContractView(
    int ContractId, DateTime StartsAt, DateTime EndsAt, int LengthMonths, StudentCounts Students, TypePrices Prices,
    decimal MonthlyTotal);

public record UsageChatView(
    DateOnly Month,
    int DailyLimit,
    /// <summary>Licensed: messages per student per month; null without a monthly limit.</summary>
    int? MessageLimitPerStudent,
    string? CapScope,
    int StudentsUsing,
    /// <summary>Students with the chat in the contract (ChatOnly + Both); null without a contract.</summary>
    int? StudentsContracted,
    /// <summary>Student cap: students who reached the monthly limit this month.</summary>
    int? StudentsAtLimit,
    int? PoolSize,
    int? PoolUsed,
    DateOnly RenewsOn);

public record UsageCorrectionsView(
    CorrectionLimits Limits,
    int MaxOpenQuestions,
    /// <summary>Licensed with corrections only.</summary>
    CorrectionBalance? Balance,
    DateOnly? RunOutDate,
    /// <summary>The projection falls after the contract's end (or there is no trend yet).</summary>
    bool RunsOutAfterEnd);

public record UniversityUsageView(
    int UniversityId,
    string? PricingMode,
    UsageContractView? Contract,
    UsageChatView Chat,
    UsageCorrectionsView Corrections,
    /// <summary>What the banner shows (UsageAlertCodes), most urgent first.</summary>
    IReadOnlyList<string> Alerts);

/// <summary>Usage card, banner and the alert jobs (pricing v3).</summary>
public interface IUsageService
{
    /// <summary>KeyNotFoundException when the university does not exist; TenantViolationException for staff of
    /// another institution.</summary>
    Task<UniversityUsageView> GetUsageAsync(int universityId);

    /// <summary>Daily (09:00 Brasília): corrections 70/90/0, students over the contract, institution pool.</summary>
    Task RunDailyAlertsAsync();

    /// <summary>Monthly (1st, 09:00 Brasília): last month's report for every active Licensed contract.</summary>
    Task RunMonthlyReportAsync();
}
