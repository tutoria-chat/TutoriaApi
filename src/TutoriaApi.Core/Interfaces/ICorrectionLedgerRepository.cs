using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

/// <summary>Data access for the correction ledgers (pricing v3). Callers set the tenant scope.</summary>
public interface ICorrectionLedgerRepository
{
    /// <summary>Ledgers of these tests (quiz key + attempt key) of one source.</summary>
    Task<List<CorrectionLedger>> GetLedgersAsync(int universityId, string source,
        IReadOnlyCollection<(string QuizKey, string AttemptKey)> tests);

    Task<List<CorrectionAnalysis>> GetAnalysesAsync(IReadOnlyCollection<long> ledgerIds);

    /// <summary>Saves new and changed ledgers, then the analyses (whose ledger is given by reference).</summary>
    Task SaveRunAsync(IReadOnlyList<CorrectionLedger> ledgers, IReadOnlyList<(CorrectionLedger Ledger, CorrectionAnalysis Analysis)> analyses);

    /// <summary>Units taken under one contract.</summary>
    Task<int> SumUnitsAsync(int contractId);

    /// <summary>Ledgers of a university, optionally of one source and quiz/exam.</summary>
    Task<List<CorrectionLedger>> ListAsync(int universityId, string? source = null, string? quizKey = null);

    Task UpdateAsync(IReadOnlyList<CorrectionLedger> ledgers);
}
