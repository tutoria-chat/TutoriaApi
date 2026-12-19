namespace TutoriaApi.Core.Pricing;

/// <summary>Derived contract fields a super admin may set by hand (they stop following the formula).</summary>
public static class ContractManualFields
{
    public const string PriceChatOnly = "priceChatOnly";
    public const string PriceBoth = "priceBoth";
    public const string PriceGradingOnly = "priceGradingOnly";
    public const string MonthlyTotal = "monthlyTotal";
    public const string ContractTotal = "contractTotal";
    public const string CorrectionsIncluded = "correctionsIncluded";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        PriceChatOnly, PriceBoth, PriceGradingOnly, MonthlyTotal, ContractTotal, CorrectionsIncluded,
    };
}

/// <summary>
/// A contract as the dashboard sends it: the inputs, the values it shows (checked against the
/// formula unless marked manual) and the super admin's confirmations.
/// </summary>
public sealed record ContractCommand
{
    public required string PricingMode { get; init; }
    public required StudentCounts Students { get; init; }
    public int? MessageLimitPerStudent { get; init; }
    /// <summary>"student" (default) or "institution" (pooled limit × students with the Central).</summary>
    public string MessageCapScope { get; init; } = Entities.MessageCapScopes.Student;
    public int? CorrectionsPerStudentPerYear { get; init; }
    public required int LengthMonths { get; init; }
    public DateTime? StartsAt { get; init; }
    public decimal SetupFee { get; init; } = PricingCatalog.SetupFee;
    public bool ChargeSetup { get; init; } = true;

    public decimal? PriceChatOnly { get; init; }
    public decimal? PriceBoth { get; init; }
    public decimal? PriceGradingOnly { get; init; }
    public decimal? MonthlyTotal { get; init; }
    public decimal? ContractTotal { get; init; }
    public int? CorrectionsIncluded { get; init; }

    public IReadOnlyCollection<string> ManualFields { get; init; } = Array.Empty<string>();
    public bool ConfirmBelowMinimum { get; init; }
    public bool ConfirmSetupOverride { get; init; }
    public string? BillingNote { get; init; }
}

/// <summary>A simulation as the Calculadora saves it. Results are recomputed on the server.</summary>
public sealed record SimulationCommand
{
    public string? InstitutionName { get; init; }
    public int? UniversityId { get; init; }
    public required SimulationInput Input { get; init; }
    public IReadOnlyList<string> SelectedScenarios { get; init; } = Array.Empty<string>();
}

/// <summary>The catalog as the Calculadora reads it (super admin only).</summary>
public sealed record PricingCatalogView(
    string Version,
    decimal PlatformMonthly,
    decimal PlatformFloorMonthly,
    decimal PricePerExpectedMessage,
    decimal PricePerCorrection,
    decimal SetupFee,
    IReadOnlyList<MessageOptionView> MessageOptions,
    IReadOnlyList<CorrectionOptionView> CorrectionOptions,
    IReadOnlyList<int> LengthOptions,
    TypePrices PerStudentPrices,
    TypePrices PerStudentMinimums,
    CorrectionLimits LicensedCorrectionLimits,
    CorrectionLimits PerStudentCorrectionLimits,
    int MaxOpenQuestionsPerTest,
    IReadOnlyList<SliderStepView> SliderSteps)
{
    public static PricingCatalogView Current() => new(
        PricingCatalog.Version,
        PricingCatalog.PlatformMonthly,
        PricingCatalog.PlatformFloorMonthly,
        PricingCatalog.PricePerExpectedMessage,
        PricingCatalog.PricePerCorrection,
        PricingCatalog.SetupFee,
        PricingCatalog.MessageOptions.OrderBy(o => o.Key)
            .Select(o => new MessageOptionView(o.Key, o.Value, PricingCalculator.ChatBlock(o.Key))).ToList(),
        PricingCatalog.CorrectionOptions
            .Select(c => new CorrectionOptionView(c, PricingCalculator.GradingBlock(c))).ToList(),
        PricingCatalog.LengthOptions,
        new TypePrices(PricingCatalog.PerStudentChatOnly, PricingCatalog.PerStudentBoth, PricingCatalog.PerStudentGradingOnly),
        new TypePrices(PricingCatalog.PerStudentChatOnlyMinimum, PricingCatalog.PerStudentBothMinimum,
            PricingCatalog.PerStudentGradingOnlyMinimum),
        CorrectionRules.LicensedLimits,
        CorrectionRules.PerStudentLimits,
        PricingCatalog.MaxOpenQuestionsPerTest,
        new[] { new SliderStepView(100, 1000, 50), new SliderStepView(1000, 10000, 250), new SliderStepView(10000, 50000, 1000) });
}

public sealed record MessageOptionView(int Limit, int ExpectedMessages, decimal Block);
public sealed record CorrectionOptionView(int PerYear, decimal Block);
public sealed record SliderStepView(int From, int To, int Step);
