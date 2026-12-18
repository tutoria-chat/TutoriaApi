using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Pricing;

namespace TutoriaApi.Core.Interfaces;

/// <summary>The Calculadora: catalog, live simulation and saved simulations (super admin only).</summary>
public interface IPricingSimulationService
{
    PricingCatalogView GetCatalog();
    /// <summary>Per-student mode plus every Licensed combination; internals only when asked.</summary>
    SimulationResult Simulate(SimulationInput input, bool includeInternal);
    Task<(List<PricingSimulation> Items, int Total)> ListAsync(string? search, int page, int pageSize);
    Task<PricingSimulation?> GetAsync(int id);
    Task<PricingSimulation> CreateAsync(SimulationCommand command, User currentUser);
    Task<PricingSimulation> UpdateAsync(int id, SimulationCommand command, User currentUser);
    Task<PricingSimulation> DuplicateAsync(int id, User currentUser);
    Task<bool> DeleteAsync(int id, User currentUser);
}
