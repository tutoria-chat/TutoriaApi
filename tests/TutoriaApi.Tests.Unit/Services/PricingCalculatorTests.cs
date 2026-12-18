using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Pricing;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

/// <summary>Every value here comes from the owner's v3 spec (December 2026) and must match exactly.</summary>
public class PricingCalculatorTests
{
    private const string L = PricingModes.Licensed;
    private const string P = PricingModes.PerStudentUnlimited;

    private static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static Scenario Licensed(int chatOnly, int both, int gradingOnly, int? limit, int? corrections, int months = 12)
        => PricingCalculator.Price(new ScenarioInput(L, new StudentCounts(chatOnly, both, gradingOnly), months, limit, corrections));

    private static Scenario PerStudent(int chatOnly, int both, int gradingOnly, int months = 12)
        => PricingCalculator.Price(new ScenarioInput(P, new StudentCounts(chatOnly, both, gradingOnly), months));

    [Theory]
    [InlineData(500, "9.98")]
    [InlineData(600, "8.32")]
    [InlineData(1000, "4.99")]
    [InlineData(2000, "2.50")]
    [InlineData(3700, "1.35")]
    [InlineData(8000, "0.63")]
    [InlineData(20000, "0.25")]
    [InlineData(30000, "0.17")]
    public void PlatformBlock_MatchesTable(int students, string expected)
        => Assert.Equal(D(expected), PricingCalculator.PlatformBlock(students));

    [Theory]
    [InlineData(600, "4.16")]
    [InlineData(3700, "0.68")]
    [InlineData(8000, "0.32")]
    public void PlatformFloor_MatchesTable(int students, string expected)
        => Assert.Equal(D(expected), PricingCalculator.PlatformFloor(students));

    [Theory]
    [InlineData(50, "0.40")]
    [InlineData(100, "1.20")]
    [InlineData(200, "2.40")]
    public void ChatBlock_MatchesTable(int limit, string expected)
        => Assert.Equal(D(expected), PricingCalculator.ChatBlock(limit));

    [Theory]
    [InlineData(16, "1.07")]
    [InlineData(24, "1.60")]
    [InlineData(32, "2.14")]
    [InlineData(48, "3.20")]
    [InlineData(60, "4.00")]
    public void GradingBlock_MatchesTable(int corrections, string expected)
        => Assert.Equal(D(expected), PricingCalculator.GradingBlock(corrections));

    [Fact]
    public void ReferenceExample_7400ChatOnly_600Both_100Messages_24Corrections_12Months()
    {
        var s = Licensed(7400, 600, 0, 100, 24);
        Assert.Equal(1.83m, s.Prices.ChatOnly);
        Assert.Equal(3.43m, s.Prices.Both);
        Assert.Equal(15600.00m, s.MonthlyTotal);
        Assert.Equal(187200.00m, s.ContractTotal);
        Assert.Equal(14400, s.CorrectionsIncluded);
        Assert.Equal(197200.00m, s.TotalWithSetup);
        Assert.Equal(48600.00m, PerStudent(7400, 600, 0).MonthlyTotal);
    }

    [Fact]
    public void ReferenceExample_SixMonths()
    {
        var s = Licensed(7400, 600, 0, 100, 24, months: 6);
        Assert.Equal(93600.00m, s.ContractTotal);
        Assert.Equal(7200, s.CorrectionsIncluded);
    }

    [Fact]
    public void ReferenceExample_32Corrections()
    {
        var s = Licensed(7400, 600, 0, 100, 32);
        Assert.Equal(3.97m, s.Prices.Both);
        Assert.Equal(15924.00m, s.MonthlyTotal);
        Assert.Equal(191088.00m, s.ContractTotal);
        Assert.Equal(19200, s.CorrectionsIncluded);
    }

    [Theory]
    [InlineData(50, new[] { 8882, 9200, 9524, 10160, 10640 })]
    [InlineData(100, new[] { 15282, 15600, 15924, 16560, 17040 })]
    [InlineData(200, new[] { 24882, 25200, 25524, 26160, 26640 })]
    public void MonthlyTotals_7400Plus600_EveryCombination(int limit, int[] expected)
    {
        for (var i = 0; i < PricingCatalog.CorrectionOptions.Count; i++)
            Assert.Equal(expected[i], Licensed(7400, 600, 0, limit, PricingCatalog.CorrectionOptions[i]).MonthlyTotal);
    }

    [Theory]
    [InlineData(16, "1.70")]
    [InlineData(24, "2.23")]
    [InlineData(32, "2.77")]
    [InlineData(48, "3.83")]
    [InlineData(60, "4.63")]
    public void GradingOnly_8000(int corrections, string expected)
        => Assert.Equal(D(expected), Licensed(0, 0, 8000, null, corrections).Prices.GradingOnly);

    [Theory]
    [InlineData(50, 16, "2.10", 16800)]
    [InlineData(100, 24, "3.43", 27440)]
    [InlineData(200, 48, "6.23", 49840)]
    public void Both_8000(int limit, int corrections, string price, int monthly)
    {
        var s = Licensed(0, 8000, 0, limit, corrections);
        Assert.Equal(D(price), s.Prices.Both);
        Assert.Equal(monthly, s.MonthlyTotal);
    }

    [Fact]
    public void TwentyThousand_12000ChatOnly_8000Both()
    {
        var s = Licensed(12000, 8000, 0, 100, 24);
        Assert.Equal(1.45m, s.Prices.ChatOnly);
        Assert.Equal(3.05m, s.Prices.Both);
        Assert.Equal(41800.00m, s.MonthlyTotal);
    }

    [Fact]
    public void ThreeTypes_5000_2000_1000()
    {
        var s = Licensed(5000, 2000, 1000, 100, 24);
        Assert.Equal(1.83m, s.Prices.ChatOnly);
        Assert.Equal(3.43m, s.Prices.Both);
        Assert.Equal(2.23m, s.Prices.GradingOnly);
        Assert.Equal(18240.00m, s.MonthlyTotal);
        Assert.Equal(48000.00m, PerStudent(5000, 2000, 1000).MonthlyTotal);
    }

    [Fact]
    public void SixHundredGradingOnly_24()
    {
        var s = Licensed(0, 0, 600, null, 24);
        Assert.Equal(9.92m, s.Prices.GradingOnly);
        Assert.Equal(5952.00m, s.MonthlyTotal);
        Assert.Equal(2400.00m, PerStudent(0, 0, 600).MonthlyTotal);
    }

    [Theory]
    [InlineData(50, 893)]
    [InlineData(100, 1042)]
    [InlineData(200, 1390)]
    public void BreakEven_ChatOnly(int limit, int expected)
        => Assert.Equal(expected, PricingCalculator.BreakEvenStudents(StudentTypes.ChatOnly, limit, null));

    [Theory]
    [InlineData(16, 1709)]
    [InlineData(24, 2088)]
    [InlineData(32, 2698)]
    [InlineData(48, 6317)]
    public void BreakEven_GradingOnly(int corrections, int expected)
        => Assert.Equal(expected, PricingCalculator.BreakEvenStudents(StudentTypes.GradingOnly, null, corrections));

    [Fact]
    public void BreakEven_GradingOnly_60_Never()
        => Assert.Null(PricingCalculator.BreakEvenStudents(StudentTypes.GradingOnly, null, 60));

    [Theory]
    [InlineData(50, new[] { 904, 1000, 1122, 1472, 1927 })]
    [InlineData(100, new[] { 1058, 1191, 1368, 1927, 2788 })]
    [InlineData(200, new[] { 1418, 1669, 2037, 3590, 8458 })]
    public void BreakEven_Both(int limit, int[] expected)
    {
        for (var i = 0; i < PricingCatalog.CorrectionOptions.Count; i++)
            Assert.Equal(expected[i],
                PricingCalculator.BreakEvenStudents(StudentTypes.Both, limit, PricingCatalog.CorrectionOptions[i]));
    }

    [Fact]
    public void BreakEven_IsTheFirstCountStrictlyCheaper()
    {
        foreach (var limit in PricingCatalog.MessageOptions.Keys)
        foreach (var corrections in PricingCatalog.CorrectionOptions)
        {
            var n = PricingCalculator.BreakEvenStudents(StudentTypes.Both, limit, corrections)!.Value;
            Assert.True(Licensed(0, n, 0, limit, corrections).Prices.Both < 7m);
            Assert.False(Licensed(0, n - 1, 0, limit, corrections).Prices.Both < 7m);
        }
    }

    [Fact]
    public void Minimums_AreFloorPlusOtherBlocks()
    {
        var s = Licensed(0, 0, 600, null, 24);
        Assert.Equal(4.16m + 1.60m, s.Minimums!.GradingOnly);
        var chat = Licensed(600, 0, 0, 50, null);
        Assert.Equal(4.56m, chat.Minimums!.ChatOnly);
        var perStudent = PerStudent(10, 10, 10);
        Assert.Equal(new TypePrices(4.80m, 6.00m, 3.50m), perStudent.Minimums);
    }

    [Fact]
    public void NegotiatedBelowMinimum_IsFlagged_AndTotalsFollowIt()
    {
        var s = PricingCalculator.Price(new ScenarioInput(L, new StudentCounts(7400, 600, 0), 12, 100, 24,
            Negotiated: new NegotiatedPrices(1.40m, null, null)));
        var chat = s.Lines.Single(l => l.Type == StudentTypes.ChatOnly);
        Assert.Equal(1.40m, chat.PricePerStudent);
        Assert.True(chat.BelowMinimum); // floor 0,32 + chat 1,20 = 1,52
        Assert.True(chat.Negotiated);
        Assert.Equal(7400 * 1.40m + 600 * 3.43m, s.MonthlyTotal);
        Assert.False(s.Lines.Single(l => l.Type == StudentTypes.Both).BelowMinimum);
    }

    [Fact]
    public void Schedule_SetupInMonthOne_OrNotCharged()
    {
        var s = Licensed(7400, 600, 0, 100, 24);
        Assert.Equal(12, s.Schedule.Count);
        Assert.Equal(25600m, s.Schedule[0].Total);
        Assert.Equal(15600m, s.Schedule[1].Total);
        Assert.Equal(197200m, s.Schedule.Sum(r => r.Total));

        var noSetup = PricingCalculator.Price(new ScenarioInput(L, new StudentCounts(7400, 600, 0), 12, 100, 24,
            ChargeSetup: false));
        Assert.Equal(187200m, noSetup.TotalWithSetup);
        Assert.Equal(15600m, noSetup.Schedule[0].Total);
    }

    [Fact]
    public void Simulate_FullGrid_AndCheapest()
    {
        var r = PricingCalculator.Simulate(new SimulationInput(new StudentCounts(7400, 600, 0), 12));
        Assert.Equal("v3", r.PricingVersion);
        Assert.Equal(15, r.Licensed.Count);
        Assert.Equal(new[] { 50, 100, 200 }, r.MessageAxis);
        Assert.Equal(PricingCatalog.CorrectionOptions, r.CorrectionAxis);
        Assert.Equal(PricingCalculator.LicensedKey(50, 16), r.CheapestKey);
        Assert.Single(r.Licensed, x => x.IsCheapest);
        Assert.False(r.PerStudent.IsCheapest);
        var ref100 = r.Licensed.Single(x => x.Key == PricingCalculator.LicensedKey(100, 24));
        Assert.Equal(48600m - 15600m, ref100.SavingPerMonth);
    }

    [Fact]
    public void Simulate_OneAxis_WhenAModuleHasNoStudents()
    {
        var gradingOnly = PricingCalculator.Simulate(new SimulationInput(new StudentCounts(0, 0, 600), 12));
        Assert.Empty(gradingOnly.MessageAxis);
        Assert.Equal(5, gradingOnly.Licensed.Count);
        Assert.All(gradingOnly.Licensed, x => Assert.Null(x.MessageLimit));
        Assert.True(gradingOnly.PerStudent.IsCheapest);
        Assert.All(gradingOnly.Licensed, x => Assert.Null(x.SavingPerMonth));

        var chatOnly = PricingCalculator.Simulate(new SimulationInput(new StudentCounts(8000, 0, 0), 6));
        Assert.Empty(chatOnly.CorrectionAxis);
        Assert.Equal(3, chatOnly.Licensed.Count);
        Assert.All(chatOnly.Licensed, x => Assert.Null(x.CorrectionsIncluded));
    }

    [Fact]
    public void PerStudentMode_CountsNoCorrections_AndHasNoBlocks()
    {
        var s = PerStudent(100, 100, 100);
        Assert.Null(s.CorrectionsIncluded);
        Assert.Null(s.Blocks);
        Assert.Equal(new TypePrices(6m, 7m, 4m), s.Prices);
    }

    [Theory]
    [InlineData(0, 0, 0, 12)]
    [InlineData(-1, 10, 0, 12)]
    [InlineData(10, 0, 0, 9)]
    public void InvalidInputs_Throw400(int chatOnly, int both, int gradingOnly, int months)
    {
        var ex = Assert.Throws<ApiErrorException>(() => PricingCalculator.Price(
            new ScenarioInput(L, new StudentCounts(chatOnly, both, gradingOnly), months, 100, 24)));
        Assert.Equal(400, ex.Status);
        Assert.Equal("invalid_pricing_input", ex.Code);
    }

    [Fact]
    public void InvalidOptions_Throw400()
    {
        Assert.Throws<ApiErrorException>(() => Licensed(100, 0, 0, 75, null));
        Assert.Throws<ApiErrorException>(() => Licensed(0, 0, 100, null, 20));
        Assert.Throws<ApiErrorException>(() => Licensed(100, 0, 0, null, null));
    }

    [Fact]
    public void Redact_HidesInternals_KeepsBelowMinimumFlag()
    {
        var r = PricingCalculator.Redact(PricingCalculator.Simulate(new SimulationInput(new StudentCounts(7400, 600, 0), 12,
            Negotiated: new Dictionary<string, NegotiatedPrices>
            {
                [PricingCalculator.LicensedKey(100, 24)] = new(1.00m, null, null),
            })));
        Assert.All(r.Licensed.Append(r.PerStudent), x =>
        {
            Assert.Null(x.Blocks);
            Assert.Null(x.Minimums);
            Assert.Empty(x.BreakEvens);
            Assert.All(x.Lines, l => Assert.Null(l.Minimum));
        });
        var negotiated = r.Licensed.Single(x => x.Key == PricingCalculator.LicensedKey(100, 24));
        Assert.True(negotiated.Lines.Single(l => l.Type == StudentTypes.ChatOnly).BelowMinimum);
    }
}
