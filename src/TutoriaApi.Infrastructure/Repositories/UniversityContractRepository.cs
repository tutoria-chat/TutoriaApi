using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Infrastructure.Repositories;

public class UniversityContractRepository : IUniversityContractRepository
{
    private readonly TutoriaDbContext _context;

    public UniversityContractRepository(TutoriaDbContext context)
    {
        _context = context;
    }

    public async Task<UniversityContract?> GetActiveAsync(int universityId)
        => await _context.UniversityContracts
            .Include(c => c.TopUps)
            .FirstOrDefaultAsync(c => c.UniversityId == universityId && c.Status == ContractStatuses.Active);

    public async Task<UniversityContract?> GetAsync(int universityId, int contractId)
        => await _context.UniversityContracts
            .Include(c => c.TopUps)
            .FirstOrDefaultAsync(c => c.UniversityId == universityId && c.Id == contractId);

    public async Task<List<UniversityContract>> ListAsync(int universityId)
        => await _context.UniversityContracts
            .Include(c => c.TopUps)
            .Where(c => c.UniversityId == universityId)
            .OrderByDescending(c => c.Status == ContractStatuses.Active)
            .ThenByDescending(c => c.StartsAt)
            .ThenByDescending(c => c.Id)
            .ToListAsync();

    public async Task<UniversityContract> AddAsync(UniversityContract contract)
    {
        _context.UniversityContracts.Add(contract);
        await _context.SaveChangesAsync();
        return contract;
    }

    public async Task UpdateAsync(UniversityContract contract)
    {
        _context.UniversityContracts.Update(contract);
        await _context.SaveChangesAsync();
    }

    public async Task<ContractTopUp> AddTopUpAsync(ContractTopUp topUp)
    {
        _context.ContractTopUps.Add(topUp);
        await _context.SaveChangesAsync();
        return topUp;
    }

    public async Task<Dictionary<int, string>> GetActiveModesAsync(IReadOnlyCollection<int> universityIds)
        => await _context.UniversityContracts
            .Where(c => universityIds.Contains(c.UniversityId) && c.Status == ContractStatuses.Active)
            .ToDictionaryAsync(c => c.UniversityId, c => c.PricingMode);
}
