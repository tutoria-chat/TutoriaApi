using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

/// <summary>Contracts and top-ups (tenant-scoped: callers act inside the institution's tenant scope).</summary>
public interface IUniversityContractRepository
{
    Task<UniversityContract?> GetActiveAsync(int universityId);
    Task<UniversityContract?> GetAsync(int universityId, int contractId);
    Task<List<UniversityContract>> ListAsync(int universityId);
    Task<UniversityContract> AddAsync(UniversityContract contract);
    Task UpdateAsync(UniversityContract contract);
    Task<ContractTopUp> AddTopUpAsync(ContractTopUp topUp);
    /// <summary>Pricing mode of each institution's active contract (only institutions that have one).</summary>
    Task<Dictionary<int, string>> GetActiveModesAsync(IReadOnlyCollection<int> universityIds);
}
