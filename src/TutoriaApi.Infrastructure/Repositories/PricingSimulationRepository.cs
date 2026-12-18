using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Infrastructure.Repositories;

public class PricingSimulationRepository : IPricingSimulationRepository
{
    private readonly TutoriaDbContext _context;

    public PricingSimulationRepository(TutoriaDbContext context)
    {
        _context = context;
    }

    public async Task<(List<PricingSimulation> Items, int Total)> ListAsync(string? search, int page, int pageSize)
    {
        var query = _context.PricingSimulations.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            var asNumber = int.TryParse(term, out var n) ? n : (int?)null;
            query = query.Where(s => s.InstitutionName.ToLower().Contains(term) || (asNumber != null && s.Number == asNumber));
        }
        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(s => s.CreatedAt)
            .ThenByDescending(s => s.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();
        return (items, total);
    }

    public async Task<PricingSimulation?> GetByIdAsync(int id)
        => await _context.PricingSimulations.FirstOrDefaultAsync(s => s.Id == id);

    public async Task<PricingSimulation> AddAsync(PricingSimulation simulation)
    {
        _context.PricingSimulations.Add(simulation);
        await _context.SaveChangesAsync();
        return simulation;
    }

    public async Task UpdateAsync(PricingSimulation simulation)
    {
        _context.PricingSimulations.Update(simulation);
        await _context.SaveChangesAsync();
    }

    public async Task DeleteAsync(PricingSimulation simulation)
    {
        _context.PricingSimulations.Remove(simulation);
        await _context.SaveChangesAsync();
    }
}
