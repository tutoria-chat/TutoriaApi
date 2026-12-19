using Microsoft.EntityFrameworkCore;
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
using TutoriaApi.Tests.Unit.Pricing;
using TutoriaApi.Tests.Unit.Tenancy;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

public class CorrectionServiceTests
{
    private readonly string _database = Guid.NewGuid().ToString();
    private readonly Mock<IUniversityRepository> _universities = new();
    private readonly Mock<ICourseRepository> _courses = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private DateTime _now = new(2026, 12, 18, 15, 0, 0, DateTimeKind.Utc);

    private static readonly User Admin = new()
    {
        UserId = 1, Username = "admin", FirstName = "Ada", LastName = "Admin", Email = "a@x", UserType = UserTypes.SuperAdmin,
    };

    public CorrectionServiceTests()
    {
        _universities.Setup(r => r.GetByIdAsync(It.IsAny<int>()))
            .ReturnsAsync((int id) => id == 1 ? new University { Id = 1, Name = "Uni 1", Code = "U1" } : null);
        _courses.Setup(r => r.GetByIdAsync(9)).ReturnsAsync(new Course { Id = 9, Name = "Cálculo I", Code = "C", UniversityId = 1 });
        _courses.Setup(r => r.GetByExternalCourseIdAsync(900, 1)).ReturnsAsync(new Course { Id = 9, Name = "Cálculo I", Code = "C", UniversityId = 1 });
    }

    private ITenantContext _tenant = TenantTestSupport.SuperAdmin();

    private (CorrectionService Service, TutoriaDbContext Db) Build()
    {
        var tenant = _tenant;
        var db = new TutoriaDbContext(new DbContextOptionsBuilder<TutoriaDbContext>().UseInMemoryDatabase(_database).Options, tenant);
        var service = new CorrectionService(new CorrectionLedgerRepository(db), new UniversityContractRepository(db),
            _universities.Object, _courses.Object, tenant, _audit.Object, NullLogger<CorrectionService>.Instance)
        {
            Clock = () => _now,
        };
        return (service, db);
    }

    private void Contract(TutoriaDbContext db, string mode, int? corrections, int topUp = 0)
    {
        using var _ = _tenant.Use(1);
        var c = new UniversityContract
        {
            UniversityId = 1, PricingMode = mode, Status = ContractStatuses.Active, ChatOnlyStudents = 0, BothStudents = 10,
            LengthMonths = 12, StartsAt = _now, EndsAt = _now.AddYears(1), CorrectionsIncluded = corrections,
            CorrectionsPerStudentPerYear = mode == PricingModes.Licensed ? 16 : null, FormulaSnapshot = "{}", ManualFields = "[]",
        };
        if (topUp > 0)
            c.TopUps.Add(new ContractTopUp { UniversityId = 1, Quantity = topUp, PriceBRL = topUp * 0.8m, GrantedByUserId = 1 });
        db.UniversityContracts.Add(c);
        db.SaveChanges();
    }

    private static byte[] One(int attempt, params int[] slots)
        => CorrectionRulesTests.Payload((attempt, $"Aluno {attempt}", slots, Array.Empty<int>()));

    private async Task<CorrectionRunPreparation> RunAsync(CorrectionService s, byte[] payload, string job)
    {
        var prepared = await s.PrepareAsync(1, 9, CorrectionSources.Moodle, payload);
        await s.RecordAsync(prepared, job, null);
        return prepared;
    }

    [Fact]
    public async Task FirstRun_TakesOneUnitPerTest_FromTheLicensedBalance()
    {
        var (s, db) = Build();
        Contract(db, PricingModes.Licensed, corrections: 5, topUp: 1);
        var p = await RunAsync(s, CorrectionRulesTests.Payload((1, "A", new[] { 1, 2 }, Array.Empty<int>()),
            (2, "B", new[] { 1 }, Array.Empty<int>())), "job:1");
        Assert.Equal(2, p.Summary.NewCorrections);
        Assert.Equal(4, p.Summary.BalanceLeft);
        var overview = await s.GetOverviewAsync(1);
        Assert.Equal(new CorrectionBalance(overview.Balance!.ContractId, 5, 1, 2, 4), overview.Balance);
        var quiz = Assert.Single(overview.Quizzes);
        Assert.Equal("Cálculo I", quiz.CourseName);
        Assert.Equal("55", quiz.QuizRef);
        Assert.Equal(2, quiz.Tests);
    }

    [Fact]
    public async Task Batches_StayOneCorrection_AndOneAttempt()
    {
        var (s, db) = Build();
        Contract(db, PricingModes.Licensed, corrections: 1);
        await RunAsync(s, One(1, 1, 2), "job:1");
        var second = await RunAsync(s, One(1, 3, 4), "job:2");   // "continue" with the next answers
        Assert.Equal(0, second.Summary.NewCorrections);
        Assert.Equal(0, second.Summary.Regrades);
        var t = Assert.Single((await s.GetExternalQuizUsageAsync(1, 900, 55)).Tests);
        Assert.Equal(1, t.AnalysesTotal);
        Assert.True(t.UnitConsumed);
    }

    [Fact]
    public async Task Regrades_CountUpToThreeADay_ThenRefuse()
    {
        var (s, _) = Build();
        for (var i = 0; i < 3; i++)
            await RunAsync(s, One(1, 1), $"job:{i}");
        var ex = await Assert.ThrowsAsync<PricingRuleException>(() => s.PrepareAsync(1, 9, CorrectionSources.Moodle, One(1, 1)));
        Assert.Equal(429, ex.Status);
        Assert.Equal(CorrectionSkipReasons.AttemptLimit, ex.Code);

        _now = _now.AddHours(25);
        var later = await RunAsync(s, One(1, 1), "job:9");
        Assert.Equal(1, later.Summary.Regrades);
    }

    [Fact]
    public async Task PerStudentContract_HasSixADay_AndNoBalance()
    {
        var (s, db) = Build();
        Contract(db, PricingModes.PerStudentUnlimited, corrections: null);
        for (var i = 0; i < 6; i++)
            await RunAsync(s, One(1, 1), $"job:{i}");
        await Assert.ThrowsAsync<PricingRuleException>(() => s.PrepareAsync(1, 9, CorrectionSources.Moodle, One(1, 1)));
        var usage = await s.GetExternalQuizUsageAsync(1, 900, 55);
        Assert.Null(usage.Balance);
        Assert.Equal(new CorrectionLimits(6, 15), usage.Limits);
    }

    [Fact]
    public async Task Reset_StartsTheCountAgain_AndIsAudited()
    {
        var (s, _) = Build();
        for (var i = 0; i < 3; i++)
            await RunAsync(s, One(1, 1), $"job:{i}");
        var count = await s.ResetAsync(1, CorrectionSources.Moodle, "course:9/quiz:55", "attempt:1", "Professor pediu nova análise", Admin);
        Assert.Equal(1, count);
        _now = _now.AddMinutes(1);
        var p = await RunAsync(s, One(1, 1), "job:4");
        Assert.Equal(0, p.Summary.NewCorrections);
        _audit.Verify(a => a.LogAsync(1, "admin", 1, "ResetCorrectionAttempts", "CorrectionLedger", It.IsAny<int>(),
            It.IsAny<string>(), It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
        var t = Assert.Single((await s.GetExternalQuizUsageAsync(1, 900, 55)).Tests);
        Assert.Equal((1, 1), (t.AnalysesTotal, t.ResetCount));
    }

    [Fact]
    public async Task Reset_NeedsAReason_AndAnExistingTest()
    {
        var (s, _) = Build();
        await Assert.ThrowsAsync<ApiErrorException>(() => s.ResetAsync(1, "moodle", "course:9/quiz:55", null, "x", Admin));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => s.ResetAsync(1, "moodle", "course:9/quiz:55", null, "motivo válido", Admin));
    }

    [Fact]
    public async Task BalanceExhausted_RefusesNewTests_ButStartedOnesContinue()
    {
        var (s, db) = Build();
        Contract(db, PricingModes.Licensed, corrections: 1);
        await RunAsync(s, One(1, 1), "job:1");
        var ex = await Assert.ThrowsAsync<PricingRuleException>(() => s.PrepareAsync(1, 9, CorrectionSources.Moodle, One(2, 1)));
        Assert.Equal(CorrectionSkipReasons.AllowanceExhausted, ex.Code);
        var p = await RunAsync(s, CorrectionRulesTests.Payload((1, "A", new[] { 2 }, Array.Empty<int>()),
            (2, "B", new[] { 1 }, Array.Empty<int>())), "job:2");
        Assert.Equal(1, p.Summary.TestsAnalysed);
        Assert.Equal(CorrectionSkipReasons.AllowanceExhausted, Assert.Single(p.Summary.Skipped).Reason);
    }

    [Fact]
    public async Task UnreadablePayload_PassesThroughUncounted()
    {
        var (s, _) = Build();
        var bytes = System.Text.Encoding.UTF8.GetBytes("{\"x\":1}");
        var p = await RunAsync(s, bytes, "job:1");
        Assert.Same(bytes, p.Payload);
        Assert.Empty((await s.GetOverviewAsync(1)).Quizzes);
    }

    [Fact]
    public void SplitKey_ReadsCourseAndQuiz()
    {
        Assert.Equal((9, "55"), CorrectionService.SplitKey("course:9/quiz:55"));
        Assert.Equal((null, "exam:4"), CorrectionService.SplitKey("exam:4"));
    }
}
