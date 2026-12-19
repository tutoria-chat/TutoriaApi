using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Pricing;
using TutoriaApi.Infrastructure.Data;
using TutoriaApi.Infrastructure.Repositories;
using TutoriaApi.Infrastructure.Services;
using TutoriaApi.Tests.Unit.Tenancy;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

public class UsageServiceTests
{
    private readonly string _database = Guid.NewGuid().ToString();
    private readonly Mock<IUniversityRepository> _universities = new();
    private readonly Mock<IEmailService> _email = new();
    private readonly List<(string To, UsageEmail Email, string Lang)> _sent = new();
    private DateTime _now = new(2027, 3, 10, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly March = new(2027, 3, 1);

    public UsageServiceTests()
    {
        _universities.Setup(r => r.GetByIdAsync(It.IsAny<int>())).ReturnsAsync((int id) =>
            id is 1 or 2 ? new University { Id = id, Name = $"Uni {id}", Code = $"U{id}", DailyChatMessageLimit = 40 } : null);
        _email.Setup(e => e.SendUsageAlertEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UsageEmail>(), It.IsAny<string>()))
            .Callback<string, string, UsageEmail, string>((to, _, e, lang) => _sent.Add((to, e, lang)))
            .Returns(Task.CompletedTask);
    }

    private (UsageService Service, TutoriaDbContext Db) Build(ITenantContext? tenant = null)
    {
        tenant ??= TenantTestSupport.BackgroundJob();
        var db = new TutoriaDbContext(new DbContextOptionsBuilder<TutoriaDbContext>().UseInMemoryDatabase(_database).Options, tenant);
        var service = new UsageService(new UsageRepository(db), new UniversityContractRepository(db), _universities.Object,
            new CorrectionLedgerRepository(db), _email.Object, tenant, new ConfigurationBuilder().Build(),
            NullLogger<UsageService>.Instance) { Clock = () => _now };
        return (service, db);
    }

    /// <summary>Seeds without the tenant guard (a context built without a tenant is unfiltered).</summary>
    private TutoriaDbContext Raw() => new(new DbContextOptionsBuilder<TutoriaDbContext>().UseInMemoryDatabase(_database).Options);

    private int Contract(string mode = PricingModes.Licensed, int? corrections = 1000, int? limit = 50,
        string scope = MessageCapScopes.Student, int chatOnly = 10, int both = 0, int topUp = 0)
    {
        using var db = Raw();
        var c = new UniversityContract
        {
            UniversityId = 1, PricingMode = mode, Status = ContractStatuses.Active, ChatOnlyStudents = chatOnly, BothStudents = both,
            MessageLimitPerStudent = limit, MessageCapScope = scope, LengthMonths = 12, StartsAt = _now.AddDays(-100),
            EndsAt = _now.AddDays(265), CorrectionsIncluded = corrections, PriceChatOnly = 1.83m, PriceBoth = 3.43m,
            MonthlyTotal = 100m, FormulaSnapshot = "{}", ManualFields = "[]",
        };
        if (topUp > 0)
            c.TopUps.Add(new ContractTopUp { UniversityId = 1, Quantity = topUp, PriceBRL = topUp * 0.8m, GrantedByUserId = 1 });
        db.UniversityContracts.Add(c);
        db.SaveChanges();
        return c.Id;
    }

    private void Units(int contractId, int count, DateTime at)
    {
        using var db = Raw();
        for (var i = 0; i < count; i++)
            db.CorrectionLedgers.Add(new CorrectionLedger
            {
                UniversityId = 1, ContractId = contractId, Source = "moodle", QuizOrExamKey = "course:9/quiz:1",
                AttemptKey = $"attempt:{Guid.NewGuid():N}", Analyses = 1, UnitsConsumed = 1, FirstAnalysedAt = at, LastAnalysedAt = at,
            });
        db.SaveChanges();
    }

    private void Chat(int userId, int messages, DateOnly? month = null)
    {
        using var db = Raw();
        db.StudentMonthlyChatUsages.Add(new StudentMonthlyChatUsage
        {
            UserId = userId, UniversityId = 1, Month = month ?? March, Messages = messages, FirstMessageAt = _now, LastMessageAt = _now,
        });
        if (!db.Users.Any(u => u.UserId == userId))
            db.Users.Add(new User { UserId = userId, Username = $"s{userId}", Email = $"s{userId}@x", FirstName = "Aluno", LastName = $"{userId}", UserType = UserTypes.Student, UniversityId = 1 });
        db.SaveChanges();
    }

    private void BillingManager(string language = "en")
    {
        using var db = Raw();
        var p = new Permission { Code = "subscription:manage", Resource = "subscription", Action = "manage", Category = "Subscription" };
        db.Permissions.Add(p);
        db.SaveChanges();
        db.RolePermissions.Add(new RolePermission { Role = UserTypes.Manager, PermissionId = p.Id });
        db.Users.Add(new User { UserId = 500, Username = "gestora", Email = "gestora@uni.br", FirstName = "Gi", LastName = "Gestora", UserType = UserTypes.Manager, UniversityId = 1, LanguagePreference = language });
        db.Users.Add(new User { UserId = 501, Username = "prof", Email = "prof@uni.br", FirstName = "Pro", LastName = "F", UserType = UserTypes.Professor, UniversityId = 1 });
        db.SaveChanges();
    }

    [Fact]
    public async Task Usage_LicensedStudentCap_ShowsBalanceProjectionAndChat()
    {
        var id = Contract(corrections: 1000);
        Units(id, 300, _now.AddDays(-10));   // last 30 days: 300 → 10/day
        Units(id, 400, _now.AddDays(-60));   // older: counts as used, not in the trend
        Chat(1, 50); Chat(2, 12);
        var (s, _) = Build(TenantTestSupport.Staff(1));

        var u = await s.GetUsageAsync(1);

        Assert.Equal(PricingModes.Licensed, u.PricingMode);
        Assert.Equal(new CorrectionBalance(id, 1000, 0, 700, 300), u.Corrections.Balance);
        Assert.Equal(new DateOnly(2027, 4, 9), u.Corrections.RunOutDate);   // 300 left at 10/day
        Assert.False(u.Corrections.RunsOutAfterEnd);
        Assert.Equal(new CorrectionLimits(3, 7), u.Corrections.Limits);
        Assert.Equal((2, 10, 1, 40), (u.Chat.StudentsUsing, u.Chat.StudentsContracted!.Value, u.Chat.StudentsAtLimit!.Value, u.Chat.DailyLimit));
        Assert.Equal(new DateOnly(2027, 4, 1), u.Chat.RenewsOn);
        Assert.Equal(new[] { UsageAlertCodes.CorrectionsLow }, u.Alerts);
    }

    [Fact]
    public async Task Usage_InstitutionCap_ShowsThePool()
    {
        Contract(scope: MessageCapScopes.Institution, limit: 50, chatOnly: 2, corrections: null);
        Chat(1, 95);
        var (s, _) = Build(TenantTestSupport.Staff(1));
        var u = await s.GetUsageAsync(1);
        Assert.Equal((100, 95), (u.Chat.PoolSize!.Value, u.Chat.PoolUsed!.Value));
        Assert.Null(u.Chat.StudentsAtLimit);
        Assert.Null(u.Corrections.Balance);
        Assert.Equal(new[] { UsageAlertCodes.PoolVeryLow }, u.Alerts);
    }

    [Fact]
    public async Task Usage_PerStudentMode_HasNoBalanceAndMoreAttempts()
    {
        Contract(mode: PricingModes.PerStudentUnlimited, corrections: null, limit: null);
        Chat(1, 3); Chat(2, 3);
        var (s, _) = Build(TenantTestSupport.Staff(1));
        var u = await s.GetUsageAsync(1);
        Assert.Null(u.Corrections.Balance);
        Assert.Equal(new CorrectionLimits(6, 15), u.Corrections.Limits);
        Assert.Null(u.Chat.MessageLimitPerStudent);
        Assert.Empty(u.Alerts);
    }

    [Fact]
    public async Task Usage_NoContract_DailyLimitOnly()
    {
        var (s, _) = Build(TenantTestSupport.Staff(1));
        var u = await s.GetUsageAsync(1);
        Assert.Null(u.Contract);
        Assert.Null(u.Chat.StudentsContracted);
        Assert.Equal(new CorrectionLimits(3, 7), u.Corrections.Limits);
    }

    [Fact]
    public async Task Usage_StaffOfAnotherInstitution_IsRefused()
    {
        var (s, _) = Build(TenantTestSupport.Staff(2));
        await Assert.ThrowsAsync<TenantViolationException>(() => s.GetUsageAsync(1));
    }

    [Fact]
    public async Task Usage_UnknownUniversity_Throws()
    {
        var (s, _) = Build(TenantTestSupport.SuperAdmin());
        await Assert.ThrowsAsync<KeyNotFoundException>(() => s.GetUsageAsync(9));
    }

    [Fact]
    public async Task Daily_SendsEachCorrectionsThresholdOnce_ToBillingStaffAndTutoria()
    {
        BillingManager();
        var id = Contract(corrections: 1000);
        Units(id, 750, _now.AddDays(-5));
        var (s, _) = Build();

        await s.RunDailyAlertsAsync();
        await s.RunDailyAlertsAsync();   // same day again: nothing new

        Assert.Equal(2, _sent.Count);
        Assert.Contains(_sent, x => x.To == "gestora@uni.br" && x.Lang == "en" && x.Email.Code == UsageAlertCodes.CorrectionsLow
            && x.Email.Used == 750 && x.Email.Left == 250 && !x.Email.ForTutoria);
        Assert.Contains(_sent, x => x.To == "servico@tutoria40.com.br" && x.Email.ForTutoria);
        Assert.DoesNotContain(_sent, x => x.To == "prof@uni.br");   // no subscription:manage
    }

    [Fact]
    public async Task Daily_JumpStraightToNinety_SendsOnlyTheNinety()
    {
        var id = Contract(corrections: 1000);
        Units(id, 950, _now.AddDays(-5));
        var (s, db) = Build();
        await s.RunDailyAlertsAsync();
        Assert.Equal(new[] { UsageAlertCodes.CorrectionsVeryLow }, _sent.Select(x => x.Email.Code).Distinct());
        using var raw = Raw();
        Assert.Equal(new[] { "corrections:70", "corrections:90" }, raw.UsageAlertNotifications.Select(a => a.Key).OrderBy(k => k).ToArray());
    }

    [Fact]
    public async Task Daily_TopUpBelowAThreshold_RearmsIt()
    {
        var id = Contract(corrections: 1000);
        Units(id, 950, _now.AddDays(-5));
        var (s, _) = Build();
        await s.RunDailyAlertsAsync();
        using (var raw = Raw())
        {
            raw.ContractTopUps.Add(new ContractTopUp { UniversityId = 1, ContractId = id, Quantity = 500, PriceBRL = 400, GrantedByUserId = 1 });
            raw.SaveChanges();   // 950 of 1500: back under 70%
        }
        _sent.Clear();
        await s.RunDailyAlertsAsync();
        Assert.Empty(_sent);
        using (var raw = Raw())
            Assert.Empty(raw.UsageAlertNotifications.Where(a => a.Key.StartsWith("corrections:")));
        Units(id, 120, _now.AddDays(-1));  // 1070 of 1500: 70% again
        await s.RunDailyAlertsAsync();
        Assert.Equal(UsageAlertCodes.CorrectionsLow, Assert.Single(_sent).Email.Code);
    }

    [Fact]
    public async Task Daily_NoneLeft_AndStudentsOverContract_AndPool()
    {
        Contract(corrections: 10, scope: MessageCapScopes.Institution, limit: 50, chatOnly: 1);
        Units(1, 10, _now.AddDays(-2));
        Chat(1, 30); Chat(2, 25);   // 2 students for 1 contracted; pool 55 of 50
        var (s, _) = Build();
        await s.RunDailyAlertsAsync();
        var codes = _sent.Select(x => x.Email.Code).ToHashSet();
        Assert.Equal(new HashSet<string> { UsageAlertCodes.CorrectionsEmpty, UsageAlertCodes.StudentsOverContract, UsageAlertCodes.PoolFull }, codes);
    }

    [Fact]
    public async Task Daily_IgnoresPerStudentContracts()
    {
        Contract(mode: PricingModes.PerStudentUnlimited, corrections: null, limit: null, chatOnly: 1);
        Chat(1, 3); Chat(2, 3);
        var (s, _) = Build();
        await s.RunDailyAlertsAsync();
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task Monthly_ReportsLastMonth_NamesOnlyToTheInstitution()
    {
        BillingManager("pt-br");
        Contract(limit: 50);
        var feb = new DateOnly(2027, 2, 1);
        Chat(1, 50, feb); Chat(2, 10, feb); Chat(3, 60, feb);
        _now = new DateTime(2027, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        var (s, _) = Build();

        await s.RunMonthlyReportAsync();
        await s.RunMonthlyReportAsync();

        Assert.Equal(2, _sent.Count);
        var institution = _sent.Single(x => !x.Email.ForTutoria).Email;
        Assert.Equal((feb, 3, 10, 2), (institution.Month!.Value, institution.StudentsUsing!.Value, institution.StudentsContracted!.Value, institution.StudentsAtLimit!.Value));
        Assert.Equal(new[] { "Aluno 1", "Aluno 3" }, institution.StudentsAtLimitNames);
        Assert.Null(_sent.Single(x => x.Email.ForTutoria).Email.StudentsAtLimitNames);
    }
}
