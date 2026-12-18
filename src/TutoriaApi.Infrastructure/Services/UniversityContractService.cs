using System.Text.Json;
using Microsoft.Extensions.Logging;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Pricing;

namespace TutoriaApi.Infrastructure.Services;

public class UniversityContractService : IUniversityContractService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IUniversityContractRepository _contracts;
    private readonly IUniversityRepository _universities;
    private readonly ITenantContext _tenant;
    private readonly IAuditLogService _audit;
    private readonly ILogger<UniversityContractService> _logger;

    public UniversityContractService(IUniversityContractRepository contracts, IUniversityRepository universities,
        ITenantContext tenant, IAuditLogService audit, ILogger<UniversityContractService> logger)
    {
        _contracts = contracts;
        _universities = universities;
        _tenant = tenant;
        _audit = audit;
        _logger = logger;
    }

    public async Task<List<UniversityContract>> ListAsync(int universityId)
    {
        await RequireUniversityAsync(universityId);
        using var _ = _tenant.Use(universityId);
        return await _contracts.ListAsync(universityId);
    }

    public async Task<UniversityContract?> GetActiveAsync(int universityId)
    {
        using var _ = _tenant.Use(universityId);
        return await _contracts.GetActiveAsync(universityId);
    }

    public async Task<UniversityContract> CreateAsync(int universityId, ContractCommand command, User currentUser)
    {
        var university = await RequireUniversityAsync(universityId);
        using var _ = _tenant.Use(universityId);

        if (await _contracts.GetActiveAsync(universityId) != null)
            throw new PricingRuleException(409, "active_contract_exists",
                "Esta instituição já tem um contrato ativo. Encerre-o antes de criar outro, ou edite o atual.");

        var contract = new UniversityContract { UniversityId = universityId, CreatedByUserId = currentUser.UserId };
        var priced = Apply(contract, command);
        contract = await _contracts.AddAsync(contract);

        await AuditAsync(currentUser, contract, university.Name, "Create", Describe(null, contract), priced);
        _logger.LogInformation("Contract {ContractId} created for university {UniversityId} ({Mode}) by {UserId}",
            contract.Id, universityId, contract.PricingMode, currentUser.UserId);
        return contract;
    }

    public async Task<UniversityContract> UpdateAsync(int universityId, int contractId, ContractCommand command, User currentUser)
    {
        var university = await RequireUniversityAsync(universityId);
        using var _ = _tenant.Use(universityId);

        var contract = await _contracts.GetAsync(universityId, contractId)
            ?? throw new KeyNotFoundException("Contract not found");
        if (contract.Status != ContractStatuses.Active)
            throw new PricingRuleException(409, "contract_ended", "Este contrato já foi encerrado e não pode ser editado.");

        var before = Describe(null, contract);
        var priced = Apply(contract, command);
        contract.UpdatedByUserId = currentUser.UserId;
        await _contracts.UpdateAsync(contract);

        await AuditAsync(currentUser, contract, university.Name, "Update", Diff(before, Describe(null, contract)), priced);
        return contract;
    }

    public async Task<UniversityContract> EndAsync(int universityId, int contractId, string? reason, User currentUser)
    {
        var university = await RequireUniversityAsync(universityId);
        using var _ = _tenant.Use(universityId);

        var contract = await _contracts.GetAsync(universityId, contractId)
            ?? throw new KeyNotFoundException("Contract not found");
        if (contract.Status != ContractStatuses.Active)
            throw new PricingRuleException(409, "contract_ended", "Este contrato já foi encerrado.");

        contract.Status = ContractStatuses.Ended;
        contract.EndedAt = DateTime.UtcNow;
        contract.EndedByUserId = currentUser.UserId;
        contract.EndReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        await _contracts.UpdateAsync(contract);

        await _audit.LogAsync(currentUser.UserId, currentUser.Username, universityId, "EndContract", "UniversityContract",
            contract.Id, university.Name, new Dictionary<string, (object? OldValue, object? NewValue)>
            {
                ["Status"] = (ContractStatuses.Active, ContractStatuses.Ended),
                ["Reason"] = (null, contract.EndReason),
            });
        return contract;
    }

    public async Task<ContractTopUp> AddCorrectionsTopUpAsync(int universityId, int contractId, int quantity, string? note,
        User currentUser)
    {
        var university = await RequireUniversityAsync(universityId);
        if (quantity < 1 || quantity > PricingCatalog.MaxStudentsPerType)
            throw new PricingRuleException(400, "invalid_top_up", "Informe quantas correções adicionar.");

        using var _ = _tenant.Use(universityId);
        var contract = await _contracts.GetAsync(universityId, contractId)
            ?? throw new KeyNotFoundException("Contract not found");
        if (contract.Status != ContractStatuses.Active || contract.PricingMode != PricingModes.Licensed)
            throw new PricingRuleException(409, "top_up_not_allowed",
                "Correções extras só podem ser adicionadas a um contrato Licenciado ativo.");

        var topUp = await _contracts.AddTopUpAsync(new ContractTopUp
        {
            UniversityId = universityId,
            ContractId = contract.Id,
            Kind = ContractTopUpKinds.Corrections,
            Quantity = quantity,
            PriceBRL = quantity * PricingCatalog.PricePerCorrection,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            GrantedByUserId = currentUser.UserId,
        });

        await _audit.LogAsync(currentUser.UserId, currentUser.Username, universityId, "Create", "ContractTopUp", topUp.Id,
            university.Name, new Dictionary<string, (object? OldValue, object? NewValue)>
            {
                ["ContractId"] = (null, contract.Id),
                ["Corrections"] = (null, quantity),
                ["PriceBRL"] = (null, topUp.PriceBRL),
            });
        return topUp;
    }

    public async Task<Dictionary<int, (string Mode, bool HasContract)>> GetModesAsync(IReadOnlyCollection<int> universityIds,
        User currentUser)
    {
        var result = universityIds.Distinct().ToDictionary(id => id, _ => (PricingModes.PerStudentUnlimited, false));
        if (result.Count == 0) return result;

        Dictionary<int, string> active;
        if (currentUser.UserType == UserTypes.SuperAdmin)
        {
            using var _ = _tenant.Elevate("University list: pricing mode labels");
            active = await _contracts.GetActiveModesAsync(result.Keys.ToList());
        }
        else
        {
            // Staff see only their own institution; the token's tenant filters the rest out.
            active = await _contracts.GetActiveModesAsync(result.Keys.ToList());
        }

        foreach (var (id, mode) in active) result[id] = (mode, true);
        return result;
    }

    // ---------------- Pricing ----------------

    /// <summary>
    /// Recomputes the contract with the engine and writes every value onto it. Submitted values that are not
    /// marked manual must match the formula. Returns the priced scenario (for the audit).
    /// </summary>
    private static Scenario Apply(UniversityContract contract, ContractCommand c)
    {
        if (!PricingModes.IsValid(c.PricingMode))
            throw new PricingRuleException(400, "invalid_pricing_input", "Forma de cobrar inválida.");
        if (!MessageCapScopes.IsValid(c.MessageCapScope))
            throw new PricingRuleException(400, "invalid_pricing_input", "Tipo de limite de mensagens inválido.");
        var unknown = c.ManualFields.Where(f => !ContractManualFields.All.Contains(f)).ToList();
        if (unknown.Count > 0)
            throw new PricingRuleException(400, "invalid_manual_field", "Campo manual inválido.", new { fields = unknown });

        var manual = c.ManualFields.ToHashSet();
        var licensed = c.PricingMode == PricingModes.Licensed;

        NegotiatedPrices? negotiated = null;
        if (manual.Contains(ContractManualFields.PriceChatOnly) || manual.Contains(ContractManualFields.PriceBoth)
            || manual.Contains(ContractManualFields.PriceGradingOnly))
        {
            negotiated = new NegotiatedPrices(
                ManualValue(manual, ContractManualFields.PriceChatOnly, c.PriceChatOnly, c.Students.ChatOnly > 0),
                ManualValue(manual, ContractManualFields.PriceBoth, c.PriceBoth, c.Students.Both > 0),
                ManualValue(manual, ContractManualFields.PriceGradingOnly, c.PriceGradingOnly, c.Students.GradingOnly > 0));
        }

        var scenario = PricingCalculator.Price(new ScenarioInput(
            c.PricingMode, c.Students, c.LengthMonths,
            licensed ? c.MessageLimitPerStudent : null,
            licensed ? c.CorrectionsPerStudentPerYear : null,
            c.SetupFee, c.ChargeSetup, negotiated));

        // Prices that follow the formula must match what the dashboard showed.
        CheckFollowing(manual, ContractManualFields.PriceChatOnly, c.PriceChatOnly, scenario.Prices.ChatOnly, c.Students.ChatOnly > 0);
        CheckFollowing(manual, ContractManualFields.PriceBoth, c.PriceBoth, scenario.Prices.Both, c.Students.Both > 0);
        CheckFollowing(manual, ContractManualFields.PriceGradingOnly, c.PriceGradingOnly, scenario.Prices.GradingOnly,
            c.Students.GradingOnly > 0);

        var monthly = manual.Contains(ContractManualFields.MonthlyTotal)
            ? RequireManual(c.MonthlyTotal, ContractManualFields.MonthlyTotal)
            : Following(ContractManualFields.MonthlyTotal, c.MonthlyTotal, scenario.MonthlyTotal);
        var contractTotal = manual.Contains(ContractManualFields.ContractTotal)
            ? RequireManual(c.ContractTotal, ContractManualFields.ContractTotal)
            : Following(ContractManualFields.ContractTotal, c.ContractTotal, monthly * c.LengthMonths);

        int? corrections = null;
        if (licensed && scenario.CorrectionsIncluded.HasValue)
        {
            corrections = manual.Contains(ContractManualFields.CorrectionsIncluded)
                ? (int)RequireManual(c.CorrectionsIncluded, ContractManualFields.CorrectionsIncluded)
                : (int)Following(ContractManualFields.CorrectionsIncluded, c.CorrectionsIncluded, scenario.CorrectionsIncluded.Value);
        }

        // Below the minimum: a type priced under its minimum, or a monthly total under the minimum monthly.
        var minimumMonthly = scenario.Lines.Sum(l => l.Students * (l.Minimum ?? 0m));
        var belowMinimum = scenario.AnyBelowMinimum || monthly < minimumMonthly;
        if (belowMinimum && !c.ConfirmBelowMinimum)
            throw new PricingRuleException(400, "below_minimum",
                "O preço negociado está abaixo do mínimo. Confirme para seguir com esse valor.",
                new
                {
                    types = scenario.Lines.Where(l => l.BelowMinimum).Select(l => new { l.Type, l.PricePerStudent, l.Minimum }),
                    minimumMonthly,
                    monthly,
                });

        var setupOverride = !c.ChargeSetup || c.SetupFee != PricingCatalog.SetupFee;
        if (setupOverride && !c.ConfirmSetupOverride)
            throw new PricingRuleException(400, "setup_override_required",
                "A implantação foi alterada ou não será cobrada. Confirme para seguir.",
                new { catalogSetupFee = PricingCatalog.SetupFee, c.SetupFee, c.ChargeSetup });

        var startsAt = (c.StartsAt ?? DateTime.UtcNow).Date;
        contract.PricingMode = c.PricingMode;
        contract.ChatOnlyStudents = c.Students.ChatOnly;
        contract.BothStudents = c.Students.Both;
        contract.GradingOnlyStudents = c.Students.GradingOnly;
        contract.MessageLimitPerStudent = scenario.MessageLimit;
        contract.MessageCapScope = scenario.MessageLimit.HasValue ? c.MessageCapScope : MessageCapScopes.Student;
        contract.CorrectionsPerStudentPerYear = scenario.CorrectionsPerYear;
        contract.LengthMonths = c.LengthMonths;
        contract.StartsAt = DateTime.SpecifyKind(startsAt, DateTimeKind.Utc);
        contract.EndsAt = DateTime.SpecifyKind(startsAt.AddMonths(c.LengthMonths), DateTimeKind.Utc);
        contract.PriceChatOnly = scenario.Prices.ChatOnly;
        contract.PriceBoth = scenario.Prices.Both;
        contract.PriceGradingOnly = scenario.Prices.GradingOnly;
        contract.MonthlyTotal = monthly;
        contract.ContractTotal = contractTotal;
        contract.SetupFee = c.SetupFee;
        contract.ChargeSetup = c.ChargeSetup;
        contract.CorrectionsIncluded = corrections;
        contract.ManualFields = JsonSerializer.Serialize(manual.OrderBy(f => f), Json);
        contract.BelowMinimumConfirmed = belowMinimum;
        contract.SetupOverrideConfirmed = setupOverride;
        contract.BillingNote = string.IsNullOrWhiteSpace(c.BillingNote) ? null : c.BillingNote.Trim();
        contract.FormulaSnapshot = Snapshot(c, scenario, monthly, contractTotal, corrections, manual);
        return scenario;
    }

    private static decimal? ManualValue(HashSet<string> manual, string field, decimal? value, bool hasStudents)
    {
        if (!manual.Contains(field) || !hasStudents) return null;
        return RequireManual(value, field);
    }

    private static decimal RequireManual(decimal? value, string field)
    {
        if (value is null or < 0)
            throw new PricingRuleException(400, "invalid_manual_value", "Informe um valor manual válido.", new { field });
        return Math.Round(value.Value, 2, MidpointRounding.AwayFromZero);
    }

    private static void CheckFollowing(HashSet<string> manual, string field, decimal? submitted, decimal computed, bool hasStudents)
    {
        if (manual.Contains(field) || !hasStudents) return;
        Following(field, submitted, computed);
    }

    /// <summary>A value that follows the formula: absent is fine (the server fills it), different is refused.</summary>
    private static decimal Following(string field, decimal? submitted, decimal computed)
    {
        if (submitted.HasValue && Math.Round(submitted.Value, 2, MidpointRounding.AwayFromZero) != computed)
            throw new PricingRuleException(400, "tampered_value",
                "Um valor não confere com o cálculo. Recalcule ou marque o campo como manual.",
                new { field, submitted, expected = computed });
        return computed;
    }

    private static string Snapshot(ContractCommand c, Scenario s, decimal monthly, decimal contractTotal, int? corrections,
        HashSet<string> manual)
        => JsonSerializer.Serialize(new
        {
            pricingVersion = PricingCatalog.Version,
            constants = new
            {
                PricingCatalog.PlatformMonthly,
                PricingCatalog.PlatformFloorMonthly,
                PricingCatalog.PricePerExpectedMessage,
                PricingCatalog.PricePerCorrection,
                PricingCatalog.SetupFee,
                messageOptions = PricingCatalog.MessageOptions,
                correctionOptions = PricingCatalog.CorrectionOptions,
                perStudent = new { PricingCatalog.PerStudentChatOnly, PricingCatalog.PerStudentBoth, PricingCatalog.PerStudentGradingOnly },
                perStudentMinimums = new
                {
                    PricingCatalog.PerStudentChatOnlyMinimum, PricingCatalog.PerStudentBothMinimum,
                    PricingCatalog.PerStudentGradingOnlyMinimum,
                },
            },
            inputs = new
            {
                c.PricingMode,
                students = c.Students,
                messageLimit = s.MessageLimit,
                c.MessageCapScope,
                correctionsPerYear = s.CorrectionsPerYear,
                c.LengthMonths,
                c.SetupFee,
                c.ChargeSetup,
            },
            blocks = s.Blocks,
            minimums = s.Minimums,
            computed = new
            {
                prices = s.Prices,
                monthlyTotal = s.MonthlyTotal,
                contractTotal = s.ContractTotal,
                correctionsIncluded = s.CorrectionsIncluded,
            },
            final = new { prices = s.Prices, monthlyTotal = monthly, contractTotal, correctionsIncluded = corrections },
            manualFields = manual.OrderBy(f => f),
        }, Json);

    // ---------------- Helpers ----------------

    private async Task<University> RequireUniversityAsync(int universityId)
        => await _universities.GetByIdAsync(universityId) ?? throw new KeyNotFoundException("University not found");

    private static Dictionary<string, object?> Describe(object? _, UniversityContract c) => new()
    {
        ["PricingMode"] = c.PricingMode,
        ["ChatOnlyStudents"] = c.ChatOnlyStudents,
        ["BothStudents"] = c.BothStudents,
        ["GradingOnlyStudents"] = c.GradingOnlyStudents,
        ["MessageLimitPerStudent"] = c.MessageLimitPerStudent,
        ["MessageCapScope"] = c.MessageCapScope,
        ["CorrectionsPerStudentPerYear"] = c.CorrectionsPerStudentPerYear,
        ["LengthMonths"] = c.LengthMonths,
        ["StartsAt"] = c.StartsAt,
        ["PriceChatOnly"] = c.PriceChatOnly,
        ["PriceBoth"] = c.PriceBoth,
        ["PriceGradingOnly"] = c.PriceGradingOnly,
        ["MonthlyTotal"] = c.MonthlyTotal,
        ["ContractTotal"] = c.ContractTotal,
        ["SetupFee"] = c.SetupFee,
        ["ChargeSetup"] = c.ChargeSetup,
        ["CorrectionsIncluded"] = c.CorrectionsIncluded,
        ["ManualFields"] = c.ManualFields,
    };

    private static Dictionary<string, object?> Diff(Dictionary<string, object?> before, Dictionary<string, object?> after)
        => after.Where(kv => !Equals(before.GetValueOrDefault(kv.Key), kv.Value))
            .ToDictionary(kv => kv.Key, kv => kv.Value);

    private async Task AuditAsync(User user, UniversityContract contract, string universityName, string action,
        Dictionary<string, object?> values, Scenario priced)
    {
        var changes = values.ToDictionary(kv => kv.Key, kv => ((object?)null, kv.Value));
        await _audit.LogAsync(user.UserId, user.Username, contract.UniversityId, action, "UniversityContract", contract.Id,
            universityName, changes);

        if (contract.BelowMinimumConfirmed)
            await _audit.LogAsync(user.UserId, user.Username, contract.UniversityId, "PriceBelowMinimumConfirmed",
                "UniversityContract", contract.Id, universityName, new Dictionary<string, (object? OldValue, object? NewValue)>
                {
                    ["Prices"] = (null, $"{contract.PriceChatOnly}/{contract.PriceBoth}/{contract.PriceGradingOnly}"),
                    ["Minimums"] = (null, priced.Minimums == null ? null
                        : $"{priced.Minimums.ChatOnly}/{priced.Minimums.Both}/{priced.Minimums.GradingOnly}"),
                    ["MonthlyTotal"] = (null, contract.MonthlyTotal),
                });

        if (contract.SetupOverrideConfirmed)
            await _audit.LogAsync(user.UserId, user.Username, contract.UniversityId, "SetupOverrideConfirmed",
                "UniversityContract", contract.Id, universityName, new Dictionary<string, (object? OldValue, object? NewValue)>
                {
                    ["SetupFee"] = (PricingCatalog.SetupFee, contract.SetupFee),
                    ["ChargeSetup"] = (true, contract.ChargeSetup),
                });
    }
}
