using System.Text.Json;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Pricing;

namespace TutoriaApi.Infrastructure.Services;

public class PricingSimulationService : IPricingSimulationService
{
    public const int MaxSelectedScenarios = 4;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IPricingSimulationRepository _simulations;
    private readonly IUniversityRepository _universities;
    private readonly IAuditLogService _audit;

    public PricingSimulationService(IPricingSimulationRepository simulations, IUniversityRepository universities,
        IAuditLogService audit)
    {
        _simulations = simulations;
        _universities = universities;
        _audit = audit;
    }

    public PricingCatalogView GetCatalog() => PricingCatalogView.Current();

    public SimulationResult Simulate(SimulationInput input, bool includeInternal)
    {
        var result = PricingCalculator.Simulate(input);
        return includeInternal ? result : PricingCalculator.Redact(result);
    }

    public Task<(List<PricingSimulation> Items, int Total)> ListAsync(string? search, int page, int pageSize)
        => _simulations.ListAsync(search, Math.Max(1, page), Math.Clamp(pageSize, 1, 100));

    public Task<PricingSimulation?> GetAsync(int id) => _simulations.GetByIdAsync(id);

    public async Task<PricingSimulation> CreateAsync(SimulationCommand command, User currentUser)
    {
        var simulation = new PricingSimulation
        {
            CreatedByUserId = currentUser.UserId,
            CreatedByName = $"{currentUser.FirstName} {currentUser.LastName}".Trim(),
        };
        await ApplyAsync(simulation, command);
        simulation = await _simulations.AddAsync(simulation);
        await AuditAsync(currentUser, simulation, "Create");
        return simulation;
    }

    public async Task<PricingSimulation> UpdateAsync(int id, SimulationCommand command, User currentUser)
    {
        var simulation = await _simulations.GetByIdAsync(id) ?? throw new KeyNotFoundException("Simulation not found");
        await ApplyAsync(simulation, command);
        await _simulations.UpdateAsync(simulation);
        await AuditAsync(currentUser, simulation, "Update");
        return simulation;
    }

    public async Task<PricingSimulation> DuplicateAsync(int id, User currentUser)
    {
        var source = await _simulations.GetByIdAsync(id) ?? throw new KeyNotFoundException("Simulation not found");
        var input = JsonSerializer.Deserialize<SimulationInput>(source.InputsJson, Json)
            ?? throw new InvalidOperationException("Saved simulation has no inputs");
        var selected = JsonSerializer.Deserialize<List<string>>(source.SelectedScenariosJson, Json) ?? new();
        // A copy is priced again with today's catalog.
        return await CreateAsync(new SimulationCommand
        {
            InstitutionName = source.InstitutionName,
            UniversityId = source.UniversityId,
            Input = input,
            SelectedScenarios = selected,
        }, currentUser);
    }

    public async Task<bool> DeleteAsync(int id, User currentUser)
    {
        var simulation = await _simulations.GetByIdAsync(id);
        if (simulation == null) return false;
        await _simulations.DeleteAsync(simulation);
        await AuditAsync(currentUser, simulation, "Delete");
        return true;
    }

    private async Task ApplyAsync(PricingSimulation simulation, SimulationCommand command)
    {
        var name = command.InstitutionName?.Trim();
        if (command.UniversityId.HasValue)
        {
            var university = await _universities.GetByIdAsync(command.UniversityId.Value)
                ?? throw new PricingRuleException(400, "university_not_found", "Instituição não encontrada.");
            if (string.IsNullOrWhiteSpace(name)) name = university.Name;
        }
        if (string.IsNullOrWhiteSpace(name))
            throw new PricingRuleException(400, "institution_required", "Informe a instituição.");
        if (name.Length > 255) name = name[..255];

        var result = PricingCalculator.Simulate(command.Input);
        var validKeys = result.Licensed.Select(s => s.Key).Append(result.PerStudent.Key).ToHashSet();
        var selected = command.SelectedScenarios.Distinct().ToList();
        if (selected.Count > MaxSelectedScenarios)
            throw new PricingRuleException(400, "too_many_scenarios", "Escolha no máximo 4 cenários.");
        if (selected.Any(k => !validKeys.Contains(k)))
            throw new PricingRuleException(400, "invalid_scenario", "Cenário inválido para estes alunos.");

        simulation.InstitutionName = name;
        simulation.UniversityId = command.UniversityId;
        simulation.InputsJson = JsonSerializer.Serialize(command.Input, Json);
        simulation.ResultsJson = JsonSerializer.Serialize(result, Json);
        simulation.SelectedScenariosJson = JsonSerializer.Serialize(selected, Json);
        simulation.PricingVersion = result.PricingVersion;
    }

    private Task AuditAsync(User user, PricingSimulation simulation, string action)
        => _audit.LogAsync(user.UserId, user.Username, simulation.UniversityId, action, "PricingSimulation",
            simulation.Id, simulation.InstitutionName);
}
