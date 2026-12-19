using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Pricing;

namespace TutoriaApi.Infrastructure.Services;

/// <summary>
/// Usage card, dashboard banner and usage alerts (pricing v3; rules in <see cref="UsageRules"/>). No formula and no
/// percentages leave this service: the card and e-mails show counts ("X de Y"). Alerts go to the university's staff
/// with subscription:manage (in their language) and to Tutoria (counts only, never student names).
/// </summary>
public class UsageService : IUsageService
{
    private const int DefaultDailyLimit = 75;

    private readonly IUsageRepository _usage;
    private readonly IUniversityContractRepository _contracts;
    private readonly IUniversityRepository _universities;
    private readonly ICorrectionLedgerRepository _ledgers;
    private readonly IEmailService _email;
    private readonly ITenantContext _tenant;
    private readonly ILogger<UsageService> _logger;
    private readonly string _tutoriaEmail;

    /// <summary>UTC clock (tests set it).</summary>
    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    public UsageService(IUsageRepository usage, IUniversityContractRepository contracts, IUniversityRepository universities,
        ICorrectionLedgerRepository ledgers, IEmailService email, ITenantContext tenant, IConfiguration configuration,
        ILogger<UsageService> logger)
    {
        _usage = usage;
        _contracts = contracts;
        _universities = universities;
        _ledgers = ledgers;
        _email = email;
        _tenant = tenant;
        _logger = logger;
        _tutoriaEmail = configuration["Usage:TutoriaAlertEmail"] ?? "servico@tutoria40.com.br";
    }

    // ---- usage card + banner ----

    public async Task<UniversityUsageView> GetUsageAsync(int universityId)
    {
        var university = await _universities.GetByIdAsync(universityId)
            ?? throw new KeyNotFoundException("University not found");
        using var _ = _tenant.Use(universityId);
        var contract = await _contracts.GetActiveAsync(universityId);
        return await BuildAsync(university, contract, Clock());
    }

    private async Task<UniversityUsageView> BuildAsync(University university, UniversityContract? contract, DateTime now)
    {
        var month = UsageRules.BrasiliaMonth(now);
        var chat = await ChatAsync(university, contract, month);
        var corrections = await CorrectionsAsync(contract, now);

        var alerts = new List<string>();
        var correctionsStep = corrections.Balance == null ? 0
            : UsageRules.StepReached(corrections.Balance.Used, corrections.Balance.Included + corrections.Balance.TopUps);
        var poolStep = chat.PoolSize is > 0 ? UsageRules.StepReached(chat.PoolUsed ?? 0, chat.PoolSize.Value) : 0;
        if (correctionsStep == 100) alerts.Add(UsageAlertCodes.CorrectionsEmpty);
        if (poolStep == 100) alerts.Add(UsageAlertCodes.PoolFull);
        if (correctionsStep == 90) alerts.Add(UsageAlertCodes.CorrectionsVeryLow);
        if (poolStep == 90) alerts.Add(UsageAlertCodes.PoolVeryLow);
        if (IsLicensed(contract) && chat.StudentsContracted is > 0 && chat.StudentsUsing > chat.StudentsContracted)
            alerts.Add(UsageAlertCodes.StudentsOverContract);
        if (correctionsStep == 70) alerts.Add(UsageAlertCodes.CorrectionsLow);

        UsageContractView? contractView = contract == null ? null : new UsageContractView(
            contract.Id, contract.StartsAt, contract.EndsAt, contract.LengthMonths,
            new StudentCounts(contract.ChatOnlyStudents, contract.BothStudents, contract.GradingOnlyStudents),
            new TypePrices(contract.PriceChatOnly, contract.PriceBoth, contract.PriceGradingOnly),
            contract.MonthlyTotal);

        return new UniversityUsageView(university.Id, contract?.PricingMode, contractView, chat, corrections, alerts);
    }

    private static bool IsLicensed(UniversityContract? c) => c?.PricingMode == PricingModes.Licensed;

    private static int ChatStudents(UniversityContract c) => c.ChatOnlyStudents + c.BothStudents;

    private async Task<UsageChatView> ChatAsync(University university, UniversityContract? contract, DateOnly month)
    {
        var using_ = await _usage.CountChatStudentsAsync(university.Id, month);
        int? contracted = contract == null ? null : ChatStudents(contract);
        int? limit = IsLicensed(contract) ? contract!.MessageLimitPerStudent : null;
        string? scope = limit == null ? null : contract!.MessageCapScope;
        int? atLimit = null;
        int? poolSize = null;
        int? poolUsed = null;
        if (scope == MessageCapScopes.Institution)
        {
            poolSize = limit!.Value * (contracted ?? 0);
            poolUsed = await _usage.SumChatMessagesAsync(university.Id, month);
        }
        else if (limit != null)
        {
            atLimit = (await _usage.GetStudentsAtLimitAsync(university.Id, month, limit.Value)).Count;
        }
        return new UsageChatView(month, university.DailyChatMessageLimit > 0 ? university.DailyChatMessageLimit : DefaultDailyLimit,
            limit, scope, using_, contracted, atLimit, poolSize, poolUsed, month.AddMonths(1));
    }

    private async Task<UsageCorrectionsView> CorrectionsAsync(UniversityContract? contract, DateTime now)
    {
        var limits = CorrectionRules.LimitsFor(contract?.PricingMode);
        var balance = await BalanceAsync(contract);
        DateOnly? runOut = null;
        var afterEnd = true;
        if (balance != null)
        {
            var (since, days) = UsageRules.Window(contract!.StartsAt, now);
            var used = await _usage.CountUnitsSinceAsync(contract.Id, since);
            runOut = UsageRules.ProjectRunOut(balance.Left, used, days, UsageRules.BrasiliaToday(now));
            var end = DateOnly.FromDateTime(UsageRules.ToBrasilia(contract.EndsAt));
            afterEnd = runOut == null || runOut > end;
        }
        return new UsageCorrectionsView(limits, PricingCatalog.MaxOpenQuestionsPerTest, balance, runOut, afterEnd);
    }

    private async Task<CorrectionBalance?> BalanceAsync(UniversityContract? contract)
    {
        if (contract == null || contract.PricingMode != PricingModes.Licensed || contract.CorrectionsIncluded == null)
            return null;
        var topUps = contract.TopUps.Where(t => t.Kind == ContractTopUpKinds.Corrections).Sum(t => t.Quantity);
        var used = await _ledgers.SumUnitsAsync(contract.Id);
        var included = contract.CorrectionsIncluded.Value;
        return new CorrectionBalance(contract.Id, included, topUps, used, Math.Max(0, included + topUps - used));
    }

    // ---- daily alerts ----

    public async Task RunDailyAlertsAsync()
    {
        using var _ = _tenant.Elevate("Usage alerts (daily job)");
        var now = Clock();
        foreach (var contract in (await _usage.GetActiveContractsAsync()).Where(IsLicensed))
        {
            try
            {
                await DailyForContractAsync(contract, now);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Usage alerts failed for contract {ContractId} (university {UniversityId})",
                    contract.Id, contract.UniversityId);
            }
        }
    }

    private async Task DailyForContractAsync(UniversityContract contract, DateTime now)
    {
        var university = await _universities.GetByIdAsync(contract.UniversityId);
        if (university == null) return;
        var view = await BuildAsync(university, contract, now);
        var sent = (await _usage.GetAlertsAsync(contract.Id)).ToDictionary(a => a.Key);
        var month = view.Chat.Month;

        // Corrections: 70%, 90%, none left — once each; a top-up below a threshold re-arms it.
        var balance = view.Corrections.Balance;
        if (balance != null)
        {
            var step = UsageRules.StepReached(balance.Used, balance.Included + balance.TopUps);
            var rearm = sent.Values.Where(a => a.Key.StartsWith("corrections:", StringComparison.Ordinal)
                && StepOfCorrectionsKey(a.Key) > step).ToList();
            if (rearm.Count > 0)
            {
                await _usage.RemoveAlertsAsync(rearm);
                foreach (var a in rearm) sent.Remove(a.Key);
            }
            if (step > 0 && !sent.ContainsKey(UsageRules.CorrectionsKey(step)))
            {
                var email = new UsageEmail(UsageRules.CorrectionsCode(step)!, university.Id, university.Name, false,
                    Used: balance.Used, Total: balance.Included + balance.TopUps, Left: balance.Left,
                    RunOutDate: view.Corrections.RunOutDate, RunsOutAfterEnd: view.Corrections.RunsOutAfterEnd);
                var count = await SendAsync(email);
                // The lower steps are covered by this e-mail: never send them afterwards.
                foreach (var s in UsageRules.Steps.Where(s => s <= step))
                    await RecordAsync(contract, sent, UsageRules.CorrectionsKey(s), now, count);
            }
        }

        // More students using the chat than contracted: once a month, never a block.
        if (view.Chat.StudentsContracted is > 0 && view.Chat.StudentsUsing > view.Chat.StudentsContracted
            && !sent.ContainsKey(UsageRules.OveruseKey(month)))
        {
            var count = await SendAsync(new UsageEmail(UsageAlertCodes.StudentsOverContract, university.Id, university.Name,
                false, StudentsUsing: view.Chat.StudentsUsing, StudentsContracted: view.Chat.StudentsContracted, Month: month));
            await RecordAsync(contract, sent, UsageRules.OveruseKey(month), now, count);
        }

        // Institution cap: 70%, 90% and 100% of the month's pool, once each per month.
        if (view.Chat.PoolSize is > 0)
        {
            var step = UsageRules.StepReached(view.Chat.PoolUsed ?? 0, view.Chat.PoolSize.Value);
            if (step > 0 && !sent.ContainsKey(UsageRules.PoolKey(month, step)))
            {
                var count = await SendAsync(new UsageEmail(UsageRules.PoolCode(step)!, university.Id, university.Name, false,
                    PoolUsed: view.Chat.PoolUsed, PoolSize: view.Chat.PoolSize, Month: month));
                foreach (var s in UsageRules.Steps.Where(s => s <= step))
                    await RecordAsync(contract, sent, UsageRules.PoolKey(month, s), now, count);
            }
        }
    }

    private static int StepOfCorrectionsKey(string key)
    {
        var tail = key["corrections:".Length..];
        return tail == "0" ? 100 : int.TryParse(tail, out var s) ? s : 0;
    }

    private async Task RecordAsync(UniversityContract contract, Dictionary<string, UsageAlertNotification> sent, string key,
        DateTime now, int recipients)
    {
        if (sent.ContainsKey(key)) return;
        var row = new UsageAlertNotification
        {
            UniversityId = contract.UniversityId, ContractId = contract.Id, Key = key, SentAt = now, RecipientsCount = recipients,
        };
        await _usage.AddAlertAsync(row);
        sent[key] = row;
    }

    // ---- monthly report ----

    public async Task RunMonthlyReportAsync()
    {
        using var _ = _tenant.Elevate("Usage report (monthly job)");
        var now = Clock();
        var month = UsageRules.BrasiliaMonth(now).AddMonths(-1);
        foreach (var contract in (await _usage.GetActiveContractsAsync()).Where(IsLicensed))
        {
            try
            {
                if (ChatStudents(contract) <= 0) continue;
                var sent = (await _usage.GetAlertsAsync(contract.Id)).ToDictionary(a => a.Key);
                var key = UsageRules.MonthlyKey(month);
                if (sent.ContainsKey(key)) continue;
                var university = await _universities.GetByIdAsync(contract.UniversityId);
                if (university == null) continue;

                var using_ = await _usage.CountChatStudentsAsync(university.Id, month);
                var limit = contract.MessageLimitPerStudent;
                List<StudentAtLimit> atLimit = new();
                int? poolSize = null, poolUsed = null;
                if (limit != null && contract.MessageCapScope == MessageCapScopes.Institution)
                {
                    poolSize = limit.Value * ChatStudents(contract);
                    poolUsed = await _usage.SumChatMessagesAsync(university.Id, month);
                }
                else if (limit != null)
                {
                    atLimit = await _usage.GetStudentsAtLimitAsync(university.Id, month, limit.Value);
                }
                var email = new UsageEmail(UsageAlertCodes.MonthlyReport, university.Id, university.Name, false,
                    StudentsUsing: using_, StudentsContracted: ChatStudents(contract), PoolUsed: poolUsed, PoolSize: poolSize,
                    Month: month, StudentsAtLimit: limit == null || poolSize != null ? null : atLimit.Count,
                    StudentsAtLimitNames: atLimit.Select(s => s.Name).ToList(), MessageLimit: limit);
                var count = await SendAsync(email);
                await RecordAsync(contract, sent, key, now, count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Usage report failed for contract {ContractId} (university {UniversityId})",
                    contract.Id, contract.UniversityId);
            }
        }
    }

    // ---- sending ----

    /// <summary>Sends to the university's billing staff and to Tutoria (counts only). Returns the recipients reached.</summary>
    private async Task<int> SendAsync(UsageEmail email)
    {
        var recipients = await _usage.GetBillingRecipientsAsync(email.UniversityId);
        var reached = 0;
        foreach (var r in recipients)
        {
            try
            {
                await _email.SendUsageAlertEmailAsync(r.Email, r.Name, email, r.Language);
                reached++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Usage alert {Code} to user {UserId} failed", email.Code, r.UserId);
            }
        }
        try
        {
            await _email.SendUsageAlertEmailAsync(_tutoriaEmail, "Equipe Tutoria",
                email with { ForTutoria = true, StudentsAtLimitNames = null }, "pt-br");
            reached++;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Usage alert {Code} to Tutoria failed", email.Code);
        }
        _logger.LogInformation("Usage alert {Code} for university {UniversityId}: {Count} recipient(s)",
            email.Code, email.UniversityId, reached);
        return reached;
    }
}
