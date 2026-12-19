using Microsoft.Extensions.Logging;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Pricing;

namespace TutoriaApi.Infrastructure.Services;

/// <summary>
/// Corrections (pricing v3). See <see cref="CorrectionRules"/> for the rules; this service reads and writes the
/// ledgers. Every university gets the per-test limits of its mode ("Por aluno, sem limite": 6 a day, 15 in
/// total; Licensed and no contract: 3 and 7); only an active Licensed contract with corrections has a balance.
/// </summary>
public class CorrectionService : ICorrectionService
{
    private readonly ICorrectionLedgerRepository _ledgers;
    private readonly IUniversityContractRepository _contracts;
    private readonly IUniversityRepository _universities;
    private readonly ICourseRepository _courses;
    private readonly ITenantContext _tenant;
    private readonly IAuditLogService _audit;
    private readonly ILogger<CorrectionService> _logger;

    /// <summary>UTC clock (tests set it).</summary>
    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    public CorrectionService(ICorrectionLedgerRepository ledgers, IUniversityContractRepository contracts,
        IUniversityRepository universities, ICourseRepository courses, ITenantContext tenant, IAuditLogService audit,
        ILogger<CorrectionService> logger)
    {
        _ledgers = ledgers;
        _contracts = contracts;
        _universities = universities;
        _courses = courses;
        _tenant = tenant;
        _audit = audit;
        _logger = logger;
    }

    public async Task<CorrectionRunPreparation> PrepareAsync(int universityId, int courseId, string source, byte[] payload)
    {
        using var _ = _tenant.Use(universityId);
        var contract = await _contracts.GetActiveAsync(universityId);
        var limits = CorrectionRules.LimitsFor(contract?.PricingMode);
        var balance = await BalanceAsync(contract);

        var parsed = CorrectionRules.Parse(payload, courseId);
        if (parsed == null)
        {
            // Not the expected shape: the worker reports the error as it does today; nothing is counted.
            var none = new CorrectionPlan(Array.Empty<PlannedTest>(), Array.Empty<SkippedTest>());
            return new CorrectionRunPreparation(universityId, source, contract?.Id, none, payload,
                new CorrectionRunSummary(0, 0, 0, 0, Array.Empty<SkippedTestView>(), balance?.Left),
                new Dictionary<(string, string), CorrectionLedger>(),
                new Dictionary<(string, string), IReadOnlyDictionary<string, int>>());
        }

        var (root, tests) = parsed.Value;
        var keys = tests.Select(t => (t.QuizKey, t.AttemptKey)).Distinct().ToList();
        var ledgers = (await _ledgers.GetLedgersAsync(universityId, source, keys))
            .ToDictionary(l => (l.QuizOrExamKey, l.AttemptKey));
        var analyses = (await _ledgers.GetAnalysesAsync(ledgers.Values.Select(l => l.Id).ToList()))
            .GroupBy(a => a.LedgerId).ToDictionary(g => g.Key, g => g.ToList());

        var histories = new Dictionary<(string, string), TestHistory>();
        var counts = new Dictionary<(string, string), IReadOnlyDictionary<string, int>>();
        foreach (var (key, ledger) in ledgers)
        {
            var all = analyses.TryGetValue(ledger.Id, out var list) ? list : new List<CorrectionAnalysis>();
            var sinceReset = all.Where(a => ledger.LastResetAt == null || a.AnalysedAt > ledger.LastResetAt).ToList();
            histories[key] = new TestHistory(
                ledger.UnitsConsumed > 0,
                all.Select(a => a.AnswerKey).Distinct().ToList(),
                sinceReset.Select(a => (a.AnswerKey, a.AnalysedAt)).ToList());
            counts[key] = sinceReset.GroupBy(a => a.AnswerKey).ToDictionary(g => g.Key, g => g.Count());
        }

        var plan = CorrectionRules.Plan(tests, t => histories.GetValueOrDefault((t.QuizKey, t.AttemptKey)),
            limits, balance?.Left, Clock());

        var skipped = plan.Skipped
            .GroupBy(s => (s.Test.QuizKey, s.Test.AttemptKey))
            .Select(g => g.First())
            .Select(s => new SkippedTestView(s.Test.AttemptKey, s.Test.StudentLabel, s.Reason, s.AvailableAt))
            .ToList();

        if (plan.NothingToRun)
        {
            var message = plan.RefusalCode == CorrectionSkipReasons.AllowanceExhausted
                ? "As correções do contrato acabaram. Para corrigir provas novas, fale com a Tutoria para adicionar correções."
                : $"Nenhuma prova pôde ser analisada: as provas enviadas já usaram as análises permitidas " +
                  $"(até {limits.PerDay} por dia e {limits.Total} no total por prova).";
            throw new PricingRuleException(429, plan.RefusalCode, message, new { skipped, limits, balanceLeft = balance?.Left });
        }

        var firstOnly = plan.Accepted.GroupBy(a => (a.Test.QuizKey, a.Test.AttemptKey)).Select(g => g.First()).ToList();
        var analysed = firstOnly.Where(a => a.ToAnalyse.Count > 0).ToList();
        var newUnits = analysed.Count(a => a.NeedsUnit);
        var summary = new CorrectionRunSummary(
            analysed.Count,
            newUnits,
            analysed.Count(a => a.IsRegrade),
            firstOnly.Sum(a => a.OverQuestionLimit.Count),
            skipped,
            balance == null ? null : balance.Left - newUnits);

        return new CorrectionRunPreparation(universityId, source, contract?.Id, plan,
            CorrectionRules.Rewrite(root, plan), summary, ledgers, counts);
    }

    public async Task RecordAsync(CorrectionRunPreparation prepared, string requestRef, int? requestedByUserId)
    {
        using var _ = _tenant.Use(prepared.UniversityId);
        var now = Clock();
        var changed = new List<CorrectionLedger>();
        var rows = new List<(CorrectionLedger, CorrectionAnalysis)>();
        var done = new HashSet<(string, string)>();

        foreach (var test in prepared.Plan.Accepted)
        {
            var key = (test.Test.QuizKey, test.Test.AttemptKey);
            if (test.ToAnalyse.Count == 0 || !done.Add(key))
                continue;
            if (!prepared.Ledgers.TryGetValue(key, out var ledger))
            {
                ledger = new CorrectionLedger
                {
                    UniversityId = prepared.UniversityId,
                    Source = prepared.Source,
                    QuizOrExamKey = test.Test.QuizKey,
                    AttemptKey = test.Test.AttemptKey,
                    FirstAnalysedAt = now,
                };
            }
            if (test.NeedsUnit && ledger.UnitsConsumed == 0)
            {
                ledger.UnitsConsumed = 1;
                ledger.ContractId = prepared.ContractId;
            }
            ledger.StudentLabel = Truncate(test.Test.StudentLabel, 200);
            ledger.LastAnalysedAt = now;
            var counts = prepared.CountsSinceReset.GetValueOrDefault(key) ?? new Dictionary<string, int>();
            var highest = test.ToAnalyse.Max(k => counts.GetValueOrDefault(k) + 1);
            ledger.Analyses = Math.Max(counts.Values.DefaultIfEmpty(0).Max(), highest);
            changed.Add(ledger);
            foreach (var answer in test.ToAnalyse)
            {
                rows.Add((ledger, new CorrectionAnalysis
                {
                    UniversityId = prepared.UniversityId,
                    AnswerKey = Truncate(answer, 50),
                    AnalysedAt = now,
                    RequestedByUserId = requestedByUserId,
                    RequestRef = Truncate(requestRef, 100),
                }));
            }
        }

        if (changed.Count > 0)
            await _ledgers.SaveRunAsync(changed, rows);
    }

    public async Task<CorrectionLimits> GetLimitsAsync(int universityId)
    {
        using var _ = _tenant.Use(universityId);
        var contract = await _contracts.GetActiveAsync(universityId);
        return CorrectionRules.LimitsFor(contract?.PricingMode);
    }

    public async Task<CorrectionOverview> GetOverviewAsync(int universityId)
    {
        await RequireUniversityAsync(universityId);
        using var _ = _tenant.Use(universityId);
        var contract = await _contracts.GetActiveAsync(universityId);
        var limits = CorrectionRules.LimitsFor(contract?.PricingMode);
        var balance = await BalanceAsync(contract);
        var ledgers = await _ledgers.ListAsync(universityId);
        var usage = await UsageAsync(ledgers, limits);

        var sourceById = ledgers.ToDictionary(l => l.Id, l => l.Source);
        var courseNames = new Dictionary<int, string?>();
        var quizzes = new List<QuizCorrectionSummary>();
        foreach (var group in usage.GroupBy(u => (Source: sourceById[u.LedgerId], u.QuizKey)))
        {
            var (courseId, quizRef) = SplitKey(group.Key.QuizKey);
            string? courseName = null;
            if (courseId != null)
            {
                if (!courseNames.TryGetValue(courseId.Value, out courseName))
                {
                    courseName = (await _courses.GetByIdAsync(courseId.Value))?.Name;
                    courseNames[courseId.Value] = courseName;
                }
            }
            quizzes.Add(new QuizCorrectionSummary(group.Key.Source, group.Key.QuizKey, courseId, courseName, quizRef,
                group.Count(), group.Count(t => t.UnitConsumed),
                group.Count(t => t.AnalysesTotal >= limits.Total || t.AnalysesToday >= limits.PerDay),
                group.Max(t => t.LastAnalysedAt)));
        }
        return new CorrectionOverview(contract?.PricingMode, limits, balance,
            quizzes.OrderByDescending(q => q.LastAnalysedAt).ToList());
    }

    public async Task<QuizCorrectionUsage> GetQuizUsageAsync(int universityId, string? source, string? quizKey)
    {
        await RequireUniversityAsync(universityId);
        using var _ = _tenant.Use(universityId);
        var contract = await _contracts.GetActiveAsync(universityId);
        var limits = CorrectionRules.LimitsFor(contract?.PricingMode);
        var ledgers = await _ledgers.ListAsync(universityId, source, quizKey);
        return new QuizCorrectionUsage(contract?.PricingMode, limits, await BalanceAsync(contract),
            await UsageAsync(ledgers, limits));
    }

    public async Task<QuizCorrectionUsage> GetExternalQuizUsageAsync(int universityId, int externalCourseId, int quizCmid)
    {
        await RequireUniversityAsync(universityId);
        var course = await _courses.GetByExternalCourseIdAsync(externalCourseId, universityId);
        using var _ = _tenant.Use(universityId);
        var contract = await _contracts.GetActiveAsync(universityId);
        var limits = CorrectionRules.LimitsFor(contract?.PricingMode);
        var balance = await BalanceAsync(contract);
        if (course == null)
            return new QuizCorrectionUsage(contract?.PricingMode, limits, balance, Array.Empty<TestCorrectionUsage>());
        var ledgers = await _ledgers.ListAsync(universityId, CorrectionSources.Moodle, $"course:{course.Id}/quiz:{quizCmid}");
        return new QuizCorrectionUsage(contract?.PricingMode, limits, balance, await UsageAsync(ledgers, limits));
    }

    public async Task<int> ResetAsync(int universityId, string source, string quizKey, string? attemptKey, string reason,
        User currentUser)
    {
        var university = await RequireUniversityAsync(universityId);
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5)
            throw new ApiErrorException(400, "reason_required", "Informe o motivo (pelo menos 5 caracteres).");
        using var _ = _tenant.Use(universityId);
        var ledgers = (await _ledgers.ListAsync(universityId, source, quizKey))
            .Where(l => attemptKey == null || l.AttemptKey == attemptKey)
            .ToList();
        if (ledgers.Count == 0)
            throw new KeyNotFoundException("Nenhuma prova encontrada para zerar.");

        var now = Clock();
        foreach (var l in ledgers)
        {
            l.LastResetAt = now;
            l.ResetCount += 1;
            l.LastResetByUserId = currentUser.UserId;
            l.Analyses = 0;
        }
        await _ledgers.UpdateAsync(ledgers);

        await _audit.LogAsync(currentUser.UserId, currentUser.Username, universityId, "ResetCorrectionAttempts",
            "CorrectionLedger", ledgers.Count == 1 ? (int)ledgers[0].Id : 0, $"{university.Name} · {quizKey}",
            new Dictionary<string, (object? OldValue, object? NewValue)>
            {
                ["Source"] = (null, source),
                ["QuizKey"] = (null, quizKey),
                ["AttemptKey"] = (null, attemptKey ?? "(todas)"),
                ["Tests"] = (null, ledgers.Count),
                ["Reason"] = (null, reason.Trim()),
            });
        _logger.LogInformation("Correction attempts reset for {Count} test(s) of {Quiz} (university {UniversityId}) by {UserId}",
            ledgers.Count, quizKey, universityId, currentUser.UserId);
        return ledgers.Count;
    }

    // ---- helpers ----

    private async Task<CorrectionBalance?> BalanceAsync(UniversityContract? contract)
    {
        if (contract == null || contract.PricingMode != PricingModes.Licensed || contract.CorrectionsIncluded == null)
            return null;
        var topUps = contract.TopUps.Where(t => t.Kind == ContractTopUpKinds.Corrections).Sum(t => t.Quantity);
        var used = await _ledgers.SumUnitsAsync(contract.Id);
        var included = contract.CorrectionsIncluded.Value;
        return new CorrectionBalance(contract.Id, included, topUps, used, Math.Max(0, included + topUps - used));
    }

    private async Task<List<TestCorrectionUsage>> UsageAsync(List<CorrectionLedger> ledgers, CorrectionLimits limits)
    {
        var analyses = (await _ledgers.GetAnalysesAsync(ledgers.Select(l => l.Id).ToList()))
            .GroupBy(a => a.LedgerId).ToDictionary(g => g.Key, g => g.ToList());
        var now = Clock();
        var since = now.AddHours(-24);
        var result = new List<TestCorrectionUsage>();
        foreach (var l in ledgers)
        {
            var rows = (analyses.TryGetValue(l.Id, out var list) ? list : new List<CorrectionAnalysis>())
                .Where(a => l.LastResetAt == null || a.AnalysedAt > l.LastResetAt)
                .ToList();
            var byKey = rows.GroupBy(a => a.AnswerKey).ToList();
            var total = byKey.Select(g => g.Count()).DefaultIfEmpty(0).Max();
            var today = byKey.Select(g => g.Count(a => a.AnalysedAt > since)).DefaultIfEmpty(0).Max();
            DateTime? availableAt = null;
            if (total < limits.Total && today >= limits.PerDay)
            {
                foreach (var g in byKey)
                {
                    var day = g.Where(a => a.AnalysedAt > since).Select(a => a.AnalysedAt).OrderBy(t => t).ToList();
                    if (day.Count >= limits.PerDay)
                    {
                        var at = day[day.Count - limits.PerDay].AddHours(24);
                        availableAt = availableAt == null || at > availableAt ? at : availableAt;
                    }
                }
            }
            result.Add(new TestCorrectionUsage(l.Id, l.QuizOrExamKey, l.AttemptKey, l.StudentLabel, today, total,
                l.UnitsConsumed > 0, l.LastAnalysedAt, availableAt,
                l.ResetCount, l.LastResetAt));
        }
        return result;
    }

    /// <summary>"course:{id}/quiz:{cmid}" → (id, cmid); "exam:{id}" → (null, "exam:{id}").</summary>
    public static (int? CourseId, string? QuizRef) SplitKey(string key)
    {
        if (key.StartsWith("course:", StringComparison.Ordinal))
        {
            var slash = key.IndexOf('/');
            var course = slash > 7 && int.TryParse(key[7..slash], out var c) ? c : (int?)null;
            var quiz = key.IndexOf("quiz:", StringComparison.Ordinal);
            return (course, quiz >= 0 ? key[(quiz + 5)..] : null);
        }
        return (null, key);
    }

    private async Task<University> RequireUniversityAsync(int universityId)
        => await _universities.GetByIdAsync(universityId) ?? throw new KeyNotFoundException("University not found");

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
