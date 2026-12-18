namespace TutoriaApi.Core.Pricing;

/// <summary>Students of a contract or simulation, by type. Every student is counted once.</summary>
public sealed record StudentCounts(int ChatOnly, int Both, int GradingOnly)
{
    public int Total => ChatOnly + Both + GradingOnly;
    public bool HasChat => ChatOnly + Both > 0;
    public bool HasGrading => Both + GradingOnly > 0;

    public int Count(string type) => type switch
    {
        StudentTypes.ChatOnly => ChatOnly,
        StudentTypes.Both => Both,
        StudentTypes.GradingOnly => GradingOnly,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}

/// <summary>A price per student per month for each type of student.</summary>
public sealed record TypePrices(decimal ChatOnly, decimal Both, decimal GradingOnly)
{
    public decimal For(string type) => type switch
    {
        StudentTypes.ChatOnly => ChatOnly,
        StudentTypes.Both => Both,
        StudentTypes.GradingOnly => GradingOnly,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}

/// <summary>Negotiated prices for some types of student; null keeps the computed price.</summary>
public sealed record NegotiatedPrices(decimal? ChatOnly, decimal? Both, decimal? GradingOnly)
{
    public decimal? For(string type) => type switch
    {
        StudentTypes.ChatOnly => ChatOnly,
        StudentTypes.Both => Both,
        StudentTypes.GradingOnly => GradingOnly,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public bool Any => ChatOnly.HasValue || Both.HasValue || GradingOnly.HasValue;
}

/// <summary>The three Licensed blocks per student per month (internal), each already rounded up to the cent.</summary>
public sealed record LicensedBlocks(decimal Platform, decimal Chat, decimal Grading, decimal PlatformFloor);

/// <summary>One type of student in a scenario: how many, the price each, and the value per month.</summary>
public sealed record TypeLine(string Type, int Students, decimal PricePerStudent, decimal MonthlyTotal,
    decimal? Minimum, bool BelowMinimum, bool Negotiated);

/// <summary>One month of the payment schedule (month 1 carries the setup when it is charged).</summary>
public sealed record PaymentRow(int Month, decimal Setup, decimal Monthly, decimal Total);

/// <summary>Where the Licensed price per student gets below "Por aluno, sem limite" (null = never).</summary>
public sealed record BreakEven(string Type, int? Students);

/// <summary>Everything needed to price one scenario.</summary>
public sealed record ScenarioInput(
    string Mode,
    StudentCounts Students,
    int LengthMonths,
    int? MessageLimit = null,
    int? CorrectionsPerYear = null,
    decimal SetupFee = PricingCatalog.SetupFee,
    bool ChargeSetup = true,
    NegotiatedPrices? Negotiated = null);

/// <summary>One priced scenario: "Por aluno, sem limite" or one Licensed combination.</summary>
public sealed record Scenario
{
    public required string Key { get; init; }
    public required string Mode { get; init; }
    public int? MessageLimit { get; init; }
    public int? CorrectionsPerYear { get; init; }
    public required int LengthMonths { get; init; }
    public required StudentCounts Students { get; init; }

    /// <summary>The price per student per month of each type (0 for a type without students).</summary>
    public required TypePrices Prices { get; init; }
    /// <summary>Only the types that have students.</summary>
    public required IReadOnlyList<TypeLine> Lines { get; init; }
    public required decimal MonthlyTotal { get; init; }
    public required decimal ContractTotal { get; init; }
    public required decimal SetupFee { get; init; }
    public required bool ChargeSetup { get; init; }
    public required decimal TotalWithSetup { get; init; }
    public required decimal AveragePerStudent { get; init; }
    /// <summary>Corrections in the whole contract (Licensed only; null when the mode doesn't count them).</summary>
    public int? CorrectionsIncluded { get; init; }
    public required IReadOnlyList<PaymentRow> Schedule { get; init; }

    /// <summary>Saving per month against "Por aluno, sem limite" when this scenario is cheaper (Licensed only).</summary>
    public decimal? SavingPerMonth { get; init; }
    public bool IsCheapest { get; init; }
    public bool AnyBelowMinimum => Lines.Any(l => l.BelowMinimum);

    // ---- Internal (super admin only) ----
    public LicensedBlocks? Blocks { get; init; }
    /// <summary>Lowest negotiable price per type (null once redacted for the default view).</summary>
    public TypePrices? Minimums { get; init; }
    public IReadOnlyList<BreakEven> BreakEvens { get; init; } = Array.Empty<BreakEven>();
}

/// <summary>Inputs of the Calculadora: one set of students and terms, priced in every way.</summary>
public sealed record SimulationInput(
    StudentCounts Students,
    int LengthMonths,
    decimal SetupFee = PricingCatalog.SetupFee,
    bool ChargeSetup = true,
    IReadOnlyDictionary<string, NegotiatedPrices>? Negotiated = null);

/// <summary>
/// "Por aluno, sem limite" plus every Licensed combination for the inputs. An axis is empty when
/// its module has no students (then the grid has one axis only).
/// </summary>
public sealed record SimulationResult(
    string PricingVersion,
    Scenario PerStudent,
    IReadOnlyList<Scenario> Licensed,
    IReadOnlyList<int> MessageAxis,
    IReadOnlyList<int> CorrectionAxis,
    string CheapestKey);
