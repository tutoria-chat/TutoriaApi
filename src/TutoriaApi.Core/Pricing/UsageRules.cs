namespace TutoriaApi.Core.Pricing;

/// <summary>Codes the dashboard banner and the alert e-mails use.</summary>
public static class UsageAlertCodes
{
    public const string CorrectionsLow = "corrections_low";        // 70% used
    public const string CorrectionsVeryLow = "corrections_very_low"; // 90% used
    public const string CorrectionsEmpty = "corrections_empty";
    public const string StudentsOverContract = "students_over_contract";
    public const string PoolLow = "pool_low";                      // 70% of the month's pool
    public const string PoolVeryLow = "pool_very_low";             // 90%
    public const string PoolFull = "pool_full";
    public const string MonthlyReport = "monthly_report";
}

/// <summary>
/// Usage alerts and projections (pricing v3, owner 12-18). Pure: no clock, no database.
/// Corrections: e-mail at 70% used, 90% used and none left, once each per contract; a top-up that brings usage
/// back below a threshold re-arms it. Institution pool: 70%, 90% and 100% of the month's pool, once each per month.
/// Projection: corrections left ÷ the average daily use over the last 30 days (or since the contract started).
/// </summary>
public static class UsageRules
{
    public const int ProjectionWindowDays = 30;
    public static readonly int[] Steps = { 70, 90, 100 };

    /// <summary>Highest threshold reached (0, 70, 90 or 100) for used out of total. Integer math, no rounding.</summary>
    public static int StepReached(long used, long total)
    {
        if (total <= 0) return 0;
        var reached = 0;
        foreach (var s in Steps)
            if (used * 100 >= total * s) reached = s;
        return reached;
    }

    /// <summary>Projected run-out date, or null when nothing was used in the window (no trend yet).</summary>
    public static DateOnly? ProjectRunOut(int left, int usedInWindow, int windowDays, DateOnly today)
    {
        if (left <= 0) return today;
        if (usedInWindow <= 0 || windowDays <= 0) return null;
        // days = ceil(left / (used / window)) = ceil(left × window / used)
        var days = (int)Math.Ceiling((double)left * windowDays / usedInWindow);
        return today.AddDays(Math.Min(days, 36_500));
    }

    /// <summary>The projection window: the last 30 days, or since the contract started when newer (at least 1 day).</summary>
    public static (DateTime Since, int Days) Window(DateTime contractStartUtc, DateTime nowUtc)
    {
        var since = nowUtc.AddDays(-ProjectionWindowDays);
        if (contractStartUtc > since)
            since = contractStartUtc;
        var days = Math.Max(1, (int)Math.Ceiling((nowUtc - since).TotalDays));
        return (since, Math.Min(days, ProjectionWindowDays));
    }

    public static string MonthKey(DateOnly month) => $"{month.Year:D4}-{month.Month:D2}";

    public static string CorrectionsKey(int step) => step == 100 ? "corrections:0" : $"corrections:{step}";

    public static string PoolKey(DateOnly month, int step) => $"pool:{MonthKey(month)}:{step}";

    public static string OveruseKey(DateOnly month) => $"overuse:{MonthKey(month)}";

    public static string MonthlyKey(DateOnly month) => $"monthly:{MonthKey(month)}";

    /// <summary>Corrections alert code for a step (null below 70).</summary>
    public static string? CorrectionsCode(int step) => step switch
    {
        100 => UsageAlertCodes.CorrectionsEmpty,
        90 => UsageAlertCodes.CorrectionsVeryLow,
        70 => UsageAlertCodes.CorrectionsLow,
        _ => null,
    };

    public static string? PoolCode(int step) => step switch
    {
        100 => UsageAlertCodes.PoolFull,
        90 => UsageAlertCodes.PoolVeryLow,
        70 => UsageAlertCodes.PoolLow,
        _ => null,
    };

    /// <summary>Brasília calendar month (first day) of a UTC instant.</summary>
    public static DateOnly BrasiliaMonth(DateTime nowUtc)
    {
        var local = ToBrasilia(nowUtc);
        return new DateOnly(local.Year, local.Month, 1);
    }

    public static DateOnly BrasiliaToday(DateTime nowUtc) => DateOnly.FromDateTime(ToBrasilia(nowUtc));

    public static DateTime ToBrasilia(DateTime utc)
    {
        try
        {
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc),
                TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"));
        }
        catch (TimeZoneNotFoundException)
        {
            return utc.AddHours(-3);
        }
    }
}

/// <summary>One usage e-mail: what happened and the numbers to show (no formula, no percentages).</summary>
public record UsageEmail(
    string Code,
    int UniversityId,
    string UniversityName,
    /// <summary>Tutoria's own copy (servico@): counts only, never student names.</summary>
    bool ForTutoria,
    int? Used = null,
    int? Total = null,
    int? Left = null,
    DateOnly? RunOutDate = null,
    bool RunsOutAfterEnd = false,
    int? StudentsUsing = null,
    int? StudentsContracted = null,
    int? PoolUsed = null,
    int? PoolSize = null,
    DateOnly? Month = null,
    int? StudentsAtLimit = null,
    IReadOnlyList<string>? StudentsAtLimitNames = null,
    int? MessageLimit = null);
