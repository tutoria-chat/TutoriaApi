using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Pricing;

namespace TutoriaApi.Core.Interfaces;

/// <summary>
/// Contracts of an institution (super admin). The server recomputes every value with the pricing engine;
/// values that differ are refused unless marked manual; prices below the minimum and setup changes need an
/// explicit confirmation and are audit-logged.
/// </summary>
public interface IUniversityContractService
{
    Task<List<UniversityContract>> ListAsync(int universityId);
    Task<UniversityContract?> GetActiveAsync(int universityId);
    Task<UniversityContract> CreateAsync(int universityId, ContractCommand command, User currentUser);
    Task<UniversityContract> UpdateAsync(int universityId, int contractId, ContractCommand command, User currentUser);
    Task<UniversityContract> EndAsync(int universityId, int contractId, string? reason, User currentUser);
    Task<ContractTopUp> AddCorrectionsTopUpAsync(int universityId, int contractId, int quantity, string? note, User currentUser);
    /// <summary>Pricing mode per institution: the active contract's, else "PerStudentUnlimited" (no contract).</summary>
    Task<Dictionary<int, (string Mode, bool HasContract)>> GetModesAsync(IReadOnlyCollection<int> universityIds, User currentUser);
}
