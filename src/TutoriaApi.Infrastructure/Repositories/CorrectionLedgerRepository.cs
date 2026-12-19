using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Infrastructure.Repositories;

public class CorrectionLedgerRepository : ICorrectionLedgerRepository
{
    private readonly TutoriaDbContext _context;

    public CorrectionLedgerRepository(TutoriaDbContext context)
    {
        _context = context;
    }

    public async Task<List<CorrectionLedger>> GetLedgersAsync(int universityId, string source,
        IReadOnlyCollection<(string QuizKey, string AttemptKey)> tests)
    {
        if (tests.Count == 0)
            return new List<CorrectionLedger>();
        var quizKeys = tests.Select(t => t.QuizKey).Distinct().ToList();
        var attemptKeys = tests.Select(t => t.AttemptKey).Distinct().ToList();
        var wanted = tests.ToHashSet();
        var rows = await _context.CorrectionLedgers
            .Where(l => l.UniversityId == universityId && l.Source == source
                && quizKeys.Contains(l.QuizOrExamKey) && attemptKeys.Contains(l.AttemptKey))
            .ToListAsync();
        return rows.Where(l => wanted.Contains((l.QuizOrExamKey, l.AttemptKey))).ToList();
    }

    public async Task<List<CorrectionAnalysis>> GetAnalysesAsync(IReadOnlyCollection<long> ledgerIds)
    {
        if (ledgerIds.Count == 0)
            return new List<CorrectionAnalysis>();
        var ids = ledgerIds.ToList();
        return await _context.CorrectionAnalyses.Where(a => ids.Contains(a.LedgerId)).ToListAsync();
    }

    public async Task SaveRunAsync(IReadOnlyList<CorrectionLedger> ledgers,
        IReadOnlyList<(CorrectionLedger Ledger, CorrectionAnalysis Analysis)> analyses)
    {
        foreach (var l in ledgers)
        {
            if (l.Id == 0)
                _context.CorrectionLedgers.Add(l);
            else
                _context.CorrectionLedgers.Update(l);
        }
        await _context.SaveChangesAsync();
        foreach (var (ledger, analysis) in analyses)
        {
            analysis.LedgerId = ledger.Id;
            _context.CorrectionAnalyses.Add(analysis);
        }
        await _context.SaveChangesAsync();
    }

    public async Task<int> SumUnitsAsync(int contractId)
        => await _context.CorrectionLedgers.Where(l => l.ContractId == contractId).SumAsync(l => l.UnitsConsumed);

    public async Task<List<CorrectionLedger>> ListAsync(int universityId, string? source = null, string? quizKey = null)
    {
        var q = _context.CorrectionLedgers.Where(l => l.UniversityId == universityId);
        if (!string.IsNullOrEmpty(source))
            q = q.Where(l => l.Source == source);
        if (!string.IsNullOrEmpty(quizKey))
            q = q.Where(l => l.QuizOrExamKey == quizKey);
        return await q.OrderByDescending(l => l.LastAnalysedAt).ToListAsync();
    }

    public async Task UpdateAsync(IReadOnlyList<CorrectionLedger> ledgers)
    {
        _context.CorrectionLedgers.UpdateRange(ledgers);
        await _context.SaveChangesAsync();
    }
}
