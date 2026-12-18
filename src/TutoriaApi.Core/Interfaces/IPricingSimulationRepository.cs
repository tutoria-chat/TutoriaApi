using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

public interface IPricingSimulationRepository
{
    Task<(List<PricingSimulation> Items, int Total)> ListAsync(string? search, int page, int pageSize);
    Task<PricingSimulation?> GetByIdAsync(int id);
    Task<PricingSimulation> AddAsync(PricingSimulation simulation);
    Task UpdateAsync(PricingSimulation simulation);
    Task DeleteAsync(PricingSimulation simulation);
}
