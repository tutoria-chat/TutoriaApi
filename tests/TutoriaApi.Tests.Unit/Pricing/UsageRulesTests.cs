using TutoriaApi.Core.Pricing;
using Xunit;

namespace TutoriaApi.Tests.Unit.Pricing;

/// <summary>Owner rules 12-18: corrections e-mails at 70%, 90% and none left; projection = left ÷ average daily use of the
/// last 30 days (or since the contract started); institution pool at 70/90/100% of the month.</summary>
public class UsageRulesTests
{
    [Theory]
    [InlineData(0, 1000, 0)]
    [InlineData(699, 1000, 0)]
    [InlineData(700, 1000, 70)]
    [InlineData(899, 1000, 70)]
    [InlineData(900, 1000, 90)]
    [InlineData(999, 1000, 90)]
    [InlineData(1000, 1000, 100)]
    [InlineData(1200, 1000, 100)]
    [InlineData(5, 0, 0)]
    public void StepReached_UsesExactThresholds(int used, int total, int step)
        => Assert.Equal(step, UsageRules.StepReached(used, total));

    [Fact]
    public void ProjectRunOut_LeftOverDailyAverage_RoundedUp()
    {
        var today = new DateOnly(2027, 3, 10);
        // 300 used in 30 days = 10/day; 95 left → 9.5 → 10 days
        Assert.Equal(today.AddDays(10), UsageRules.ProjectRunOut(95, 300, 30, today));
        Assert.Null(UsageRules.ProjectRunOut(95, 0, 30, today));        // no trend yet
        Assert.Equal(today, UsageRules.ProjectRunOut(0, 300, 30, today)); // already out
    }

    [Fact]
    public void Window_IsThirtyDays_OrSinceTheContractStarted()
    {
        var now = new DateTime(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal((now.AddDays(-30), 30), UsageRules.Window(now.AddDays(-200), now));
        var start = now.AddDays(-5);
        Assert.Equal((start, 5), UsageRules.Window(start, now));
        Assert.Equal(1, UsageRules.Window(now.AddHours(-2), now).Days);
    }

    [Fact]
    public void Keys_AreStable()
    {
        var m = new DateOnly(2027, 3, 1);
        Assert.Equal("corrections:70", UsageRules.CorrectionsKey(70));
        Assert.Equal("corrections:0", UsageRules.CorrectionsKey(100));
        Assert.Equal("pool:2027-03:90", UsageRules.PoolKey(m, 90));
        Assert.Equal("overuse:2027-03", UsageRules.OveruseKey(m));
        Assert.Equal("monthly:2027-03", UsageRules.MonthlyKey(m));
    }

    [Fact]
    public void BrasiliaMonth_TurnsAtLocalMidnight()
    {
        // 01:00 UTC on March 1 is still February 28 in Brasília (UTC-3).
        Assert.Equal(new DateOnly(2027, 2, 1), UsageRules.BrasiliaMonth(new DateTime(2027, 3, 1, 1, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateOnly(2027, 3, 1), UsageRules.BrasiliaMonth(new DateTime(2027, 3, 1, 4, 0, 0, DateTimeKind.Utc)));
    }
}
