using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Pricing;

namespace TutoriaApi.Web.API.DTOs;

public class NegotiatedPricesDto
{
    [Range(0, 100000)] public decimal? ChatOnly { get; set; }
    [Range(0, 100000)] public decimal? Both { get; set; }
    [Range(0, 100000)] public decimal? GradingOnly { get; set; }

    public NegotiatedPrices ToModel() => new(ChatOnly, Both, GradingOnly);
}

/// <summary>Inputs of the Calculadora. Every number shown comes back from the server.</summary>
public class SimulateRequest
{
    [Range(0, PricingCatalog.MaxStudentsPerType)] public int ChatOnlyStudents { get; set; }
    [Range(0, PricingCatalog.MaxStudentsPerType)] public int BothStudents { get; set; }
    [Range(0, PricingCatalog.MaxStudentsPerType)] public int GradingOnlyStudents { get; set; }
    public int LengthMonths { get; set; } = 12;
    [Range(0, 10_000_000)] public decimal SetupFee { get; set; } = PricingCatalog.SetupFee;
    /// <summary>"Cobrar implantação".</summary>
    public bool ChargeSetup { get; set; } = true;
    /// <summary>Negotiated prices by scenario key ("per_student", "licensed:100:24", …).</summary>
    public Dictionary<string, NegotiatedPricesDto>? Negotiated { get; set; }

    public SimulationInput ToModel() => new(
        new StudentCounts(ChatOnlyStudents, BothStudents, GradingOnlyStudents),
        LengthMonths, SetupFee, ChargeSetup,
        Negotiated?.ToDictionary(kv => kv.Key, kv => kv.Value.ToModel()));
}

public class SaveSimulationRequest
{
    [MaxLength(255)] public string? InstitutionName { get; set; }
    public int? UniversityId { get; set; }
    [Required] public SimulateRequest Input { get; set; } = new();
    [MaxLength(4)] public List<string> SelectedScenarios { get; set; } = new();

    public SimulationCommand ToCommand() => new()
    {
        InstitutionName = InstitutionName,
        UniversityId = UniversityId,
        Input = Input.ToModel(),
        SelectedScenarios = SelectedScenarios,
    };
}

public class PricingSimulationSummaryDto
{
    public int Id { get; set; }
    public int Number { get; set; }
    public string InstitutionName { get; set; } = string.Empty;
    public int? UniversityId { get; set; }
    public string PricingVersion { get; set; } = string.Empty;
    public string? CreatedByName { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public static PricingSimulationSummaryDto From(PricingSimulation s) => new()
    {
        Id = s.Id,
        Number = s.Number,
        InstitutionName = s.InstitutionName,
        UniversityId = s.UniversityId,
        PricingVersion = s.PricingVersion,
        CreatedByName = s.CreatedByName,
        CreatedAt = s.CreatedAt,
        UpdatedAt = s.UpdatedAt,
    };
}

public class PricingSimulationDto : PricingSimulationSummaryDto
{
    public JsonElement Input { get; set; }
    /// <summary>Results as saved (recomputed by the server when saved); redacted unless includeInternal.</summary>
    public SimulationResult? Results { get; set; }
    public List<string> SelectedScenarios { get; set; } = new();
}

/// <summary>A contract as the "Contrato e preço" section sends it.</summary>
public class ContractRequest
{
    [Required] public string PricingMode { get; set; } = PricingModes.PerStudentUnlimited;
    [Range(0, PricingCatalog.MaxStudentsPerType)] public int ChatOnlyStudents { get; set; }
    [Range(0, PricingCatalog.MaxStudentsPerType)] public int BothStudents { get; set; }
    [Range(0, PricingCatalog.MaxStudentsPerType)] public int GradingOnlyStudents { get; set; }
    public int? MessageLimitPerStudent { get; set; }
    /// <summary>"student" (default) or "institution".</summary>
    public string MessageCapScope { get; set; } = MessageCapScopes.Student;
    public int? CorrectionsPerStudentPerYear { get; set; }
    public int LengthMonths { get; set; } = 12;
    public DateTime? StartsAt { get; set; }
    [Range(0, 10_000_000)] public decimal SetupFee { get; set; } = PricingCatalog.SetupFee;
    public bool ChargeSetup { get; set; } = true;

    public decimal? PriceChatOnly { get; set; }
    public decimal? PriceBoth { get; set; }
    public decimal? PriceGradingOnly { get; set; }
    public decimal? MonthlyTotal { get; set; }
    public decimal? ContractTotal { get; set; }
    public int? CorrectionsIncluded { get; set; }

    /// <summary>Derived fields set by hand: priceChatOnly, priceBoth, priceGradingOnly, monthlyTotal, contractTotal, correctionsIncluded.</summary>
    public List<string> ManualFields { get; set; } = new();
    public bool ConfirmBelowMinimum { get; set; }
    public bool ConfirmSetupOverride { get; set; }
    [MaxLength(2000)] public string? BillingNote { get; set; }

    public ContractCommand ToCommand() => new()
    {
        PricingMode = PricingMode,
        Students = new StudentCounts(ChatOnlyStudents, BothStudents, GradingOnlyStudents),
        MessageLimitPerStudent = MessageLimitPerStudent,
        MessageCapScope = MessageCapScope,
        CorrectionsPerStudentPerYear = CorrectionsPerStudentPerYear,
        LengthMonths = LengthMonths,
        StartsAt = StartsAt,
        SetupFee = SetupFee,
        ChargeSetup = ChargeSetup,
        PriceChatOnly = PriceChatOnly,
        PriceBoth = PriceBoth,
        PriceGradingOnly = PriceGradingOnly,
        MonthlyTotal = MonthlyTotal,
        ContractTotal = ContractTotal,
        CorrectionsIncluded = CorrectionsIncluded,
        ManualFields = ManualFields,
        ConfirmBelowMinimum = ConfirmBelowMinimum,
        ConfirmSetupOverride = ConfirmSetupOverride,
        BillingNote = BillingNote,
    };
}

public class EndContractRequest
{
    [MaxLength(500)] public string? Reason { get; set; }
}

public class CorrectionsTopUpRequest
{
    [Range(1, PricingCatalog.MaxStudentsPerType)] public int Quantity { get; set; }
    [MaxLength(500)] public string? Note { get; set; }
}

public class ContractTopUpDto
{
    public int Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal PriceBRL { get; set; }
    public string? Note { get; set; }
    public int GrantedByUserId { get; set; }
    public DateTime? CreatedAt { get; set; }

    public static ContractTopUpDto From(ContractTopUp t) => new()
    {
        Id = t.Id, Kind = t.Kind, Quantity = t.Quantity, PriceBRL = t.PriceBRL, Note = t.Note,
        GrantedByUserId = t.GrantedByUserId, CreatedAt = t.CreatedAt,
    };
}

/// <summary>A contract for super admins (the snapshot carries the formula internals).</summary>
public class UniversityContractDto
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public int Id { get; set; }
    public int UniversityId { get; set; }
    public string PricingMode { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int ChatOnlyStudents { get; set; }
    public int BothStudents { get; set; }
    public int GradingOnlyStudents { get; set; }
    public int? MessageLimitPerStudent { get; set; }
    public string MessageCapScope { get; set; } = MessageCapScopes.Student;
    public int? CorrectionsPerStudentPerYear { get; set; }
    public int LengthMonths { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public decimal PriceChatOnly { get; set; }
    public decimal PriceBoth { get; set; }
    public decimal PriceGradingOnly { get; set; }
    public decimal MonthlyTotal { get; set; }
    public decimal ContractTotal { get; set; }
    public decimal SetupFee { get; set; }
    public bool ChargeSetup { get; set; }
    public int? CorrectionsIncluded { get; set; }
    public int CorrectionsTopUps { get; set; }
    public List<string> ManualFields { get; set; } = new();
    public bool BelowMinimumConfirmed { get; set; }
    public bool SetupOverrideConfirmed { get; set; }
    public string? BillingNote { get; set; }
    public JsonElement FormulaSnapshot { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string? EndReason { get; set; }
    public List<ContractTopUpDto> TopUps { get; set; } = new();

    public static UniversityContractDto From(UniversityContract c) => new()
    {
        Id = c.Id,
        UniversityId = c.UniversityId,
        PricingMode = c.PricingMode,
        Status = c.Status,
        ChatOnlyStudents = c.ChatOnlyStudents,
        BothStudents = c.BothStudents,
        GradingOnlyStudents = c.GradingOnlyStudents,
        MessageLimitPerStudent = c.MessageLimitPerStudent,
        MessageCapScope = c.MessageCapScope,
        CorrectionsPerStudentPerYear = c.CorrectionsPerStudentPerYear,
        LengthMonths = c.LengthMonths,
        StartsAt = c.StartsAt,
        EndsAt = c.EndsAt,
        PriceChatOnly = c.PriceChatOnly,
        PriceBoth = c.PriceBoth,
        PriceGradingOnly = c.PriceGradingOnly,
        MonthlyTotal = c.MonthlyTotal,
        ContractTotal = c.ContractTotal,
        SetupFee = c.SetupFee,
        ChargeSetup = c.ChargeSetup,
        CorrectionsIncluded = c.CorrectionsIncluded,
        CorrectionsTopUps = c.TopUps.Where(t => t.Kind == ContractTopUpKinds.Corrections).Sum(t => t.Quantity),
        ManualFields = JsonSerializer.Deserialize<List<string>>(c.ManualFields, Json) ?? new(),
        BelowMinimumConfirmed = c.BelowMinimumConfirmed,
        SetupOverrideConfirmed = c.SetupOverrideConfirmed,
        BillingNote = c.BillingNote,
        FormulaSnapshot = JsonDocument.Parse(string.IsNullOrWhiteSpace(c.FormulaSnapshot) ? "{}" : c.FormulaSnapshot).RootElement.Clone(),
        CreatedByUserId = c.CreatedByUserId,
        CreatedAt = c.CreatedAt,
        UpdatedAt = c.UpdatedAt,
        EndedAt = c.EndedAt,
        EndReason = c.EndReason,
        TopUps = c.TopUps.OrderByDescending(t => t.CreatedAt).Select(ContractTopUpDto.From).ToList(),
    };
}
