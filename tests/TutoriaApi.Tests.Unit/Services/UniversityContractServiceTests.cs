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
using TutoriaApi.Tests.Unit.Tenancy;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

public class UniversityContractServiceTests
{
    private readonly string _database = Guid.NewGuid().ToString();
    private readonly Mock<IUniversityRepository> _universities = new();
    private readonly Mock<IAuditLogService> _audit = new();

    private static readonly User Admin = new()
    {
        UserId = 1, Username = "admin", FirstName = "Ada", LastName = "Admin", Email = "a@x", UserType = UserTypes.SuperAdmin,
    };

    public UniversityContractServiceTests()
    {
        _universities.Setup(r => r.GetByIdAsync(It.IsAny<int>()))
            .ReturnsAsync((int id) => id is 1 or 2 ? new University { Id = id, Name = $"Uni {id}", Code = $"U{id}" } : null);
    }

    private (UniversityContractService Service, TutoriaDbContext Db) Build(ITenantContext? tenant = null)
    {
        tenant ??= TenantTestSupport.SuperAdmin();
        var db = new TutoriaDbContext(new DbContextOptionsBuilder<TutoriaDbContext>().UseInMemoryDatabase(_database).Options, tenant);
        var service = new UniversityContractService(new UniversityContractRepository(db), _universities.Object, tenant,
            _audit.Object, NullLogger<UniversityContractService>.Instance);
        return (service, db);
    }

    private static ContractCommand Reference(Action<ContractCommandBuilder>? edit = null)
    {
        var b = new ContractCommandBuilder();
        edit?.Invoke(b);
        return b.Build();
    }

    /// <summary>7.400 chat only + 600 both, 100 messages, 24 corrections, 12 months (the owner's reference case).</summary>
    private sealed class ContractCommandBuilder
    {
        public string Mode = PricingModes.Licensed;
        public StudentCounts Students = new(7400, 600, 0);
        public int? Limit = 100;
        public int? Corrections = 24;
        public string CapScope = MessageCapScopes.Student;
        public decimal SetupFee = 10000m;
        public bool ChargeSetup = true;
        public decimal? PriceChatOnly = 1.83m;
        public decimal? PriceBoth = 3.43m;
        public decimal? MonthlyTotal = 15600m;
        public decimal? ContractTotal = 187200m;
        public int? CorrectionsIncluded = 14400;
        public List<string> Manual = new();
        public bool ConfirmBelowMinimum;
        public bool ConfirmSetup;

        public ContractCommand Build() => new()
        {
            PricingMode = Mode,
            Students = Students,
            MessageLimitPerStudent = Limit,
            MessageCapScope = CapScope,
            CorrectionsPerStudentPerYear = Corrections,
            LengthMonths = 12,
            StartsAt = new DateTime(2027, 2, 1),
            SetupFee = SetupFee,
            ChargeSetup = ChargeSetup,
            PriceChatOnly = PriceChatOnly,
            PriceBoth = PriceBoth,
            MonthlyTotal = MonthlyTotal,
            ContractTotal = ContractTotal,
            CorrectionsIncluded = CorrectionsIncluded,
            ManualFields = Manual,
            ConfirmBelowMinimum = ConfirmBelowMinimum,
            ConfirmSetupOverride = ConfirmSetup,
        };
    }

    [Fact]
    public async Task CreateAsync_ReferenceCase_StoresFormulaValuesAndSnapshot()
    {
        var (service, db) = Build();

        var c = await service.CreateAsync(1, Reference(), Admin);

        Assert.Equal(1.83m, c.PriceChatOnly);
        Assert.Equal(3.43m, c.PriceBoth);
        Assert.Equal(0m, c.PriceGradingOnly);
        Assert.Equal(15600m, c.MonthlyTotal);
        Assert.Equal(187200m, c.ContractTotal);
        Assert.Equal(14400, c.CorrectionsIncluded);
        Assert.Equal(new DateTime(2028, 2, 1), c.EndsAt);
        Assert.Contains("\"pricingVersion\":\"v3\"", c.FormulaSnapshot);
        Assert.Contains("\"platform\":0.63", c.FormulaSnapshot);
        Assert.False(c.BelowMinimumConfirmed);
        Assert.False(c.SetupOverrideConfirmed);
        _audit.Verify(a => a.LogAsync(1, "admin", 1, "Create", "UniversityContract", c.Id, "Uni 1",
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);

        Assert.Equal(1, await db.UniversityContracts.IgnoreQueryFilters().CountAsync());
    }

    [Fact]
    public async Task CreateAsync_ValuesLeftOut_AreFilledByTheServer()
    {
        var (service, _) = Build();
        var c = await service.CreateAsync(1, Reference(b =>
        {
            b.PriceChatOnly = null; b.PriceBoth = null; b.MonthlyTotal = null; b.ContractTotal = null; b.CorrectionsIncluded = null;
        }), Admin);
        Assert.Equal(15600m, c.MonthlyTotal);
        Assert.Equal(14400, c.CorrectionsIncluded);
    }

    [Theory]
    [InlineData("monthly")]
    [InlineData("price")]
    [InlineData("corrections")]
    public async Task CreateAsync_TamperedValue_IsRefused(string field)
    {
        var (service, _) = Build();
        var ex = await Assert.ThrowsAsync<PricingRuleException>(() => service.CreateAsync(1, Reference(b =>
        {
            if (field == "monthly") b.MonthlyTotal = 9000m;
            if (field == "price") b.PriceBoth = 2.00m;
            if (field == "corrections") b.CorrectionsIncluded = 99999;
        }), Admin));
        Assert.Equal(400, ex.Status);
        Assert.Equal("tampered_value", ex.Code);
    }

    [Fact]
    public async Task CreateAsync_ManualPriceAboveMinimum_FollowsIntoTotals()
    {
        var (service, _) = Build();
        var c = await service.CreateAsync(1, Reference(b =>
        {
            b.Manual = new() { ContractManualFields.PriceChatOnly };
            b.PriceChatOnly = 1.60m; // minimum: floor 0,32 + chat 1,20 = 1,52
            b.MonthlyTotal = 7400 * 1.60m + 600 * 3.43m;
            b.ContractTotal = (7400 * 1.60m + 600 * 3.43m) * 12;
        }), Admin);
        Assert.Equal(1.60m, c.PriceChatOnly);
        Assert.Equal(7400 * 1.60m + 600 * 3.43m, c.MonthlyTotal);
        Assert.Contains("priceChatOnly", c.ManualFields);
        Assert.False(c.BelowMinimumConfirmed);
    }

    [Fact]
    public async Task CreateAsync_BelowMinimum_NeedsConfirmation_ThenAudits()
    {
        var (service, _) = Build();
        void Low(ContractCommandBuilder b)
        {
            b.Manual = new() { ContractManualFields.PriceChatOnly };
            b.PriceChatOnly = 1.40m;
            b.MonthlyTotal = null;
            b.ContractTotal = null;
        }

        var ex = await Assert.ThrowsAsync<PricingRuleException>(() => service.CreateAsync(1, Reference(Low), Admin));
        Assert.Equal("below_minimum", ex.Code);

        var c = await service.CreateAsync(1, Reference(b => { Low(b); b.ConfirmBelowMinimum = true; }), Admin);
        Assert.True(c.BelowMinimumConfirmed);
        _audit.Verify(a => a.LogAsync(1, "admin", 1, "PriceBelowMinimumConfirmed", "UniversityContract", c.Id, "Uni 1",
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_ManualMonthlyBelowMinimumMonthly_NeedsConfirmation()
    {
        var (service, _) = Build();
        var ex = await Assert.ThrowsAsync<PricingRuleException>(() => service.CreateAsync(1, Reference(b =>
        {
            b.Manual = new() { ContractManualFields.MonthlyTotal };
            b.MonthlyTotal = 5000m;
            b.ContractTotal = null;
        }), Admin));
        Assert.Equal("below_minimum", ex.Code);
    }

    [Fact]
    public async Task CreateAsync_SetupNotCharged_NeedsConfirmation_ThenAudits()
    {
        var (service, _) = Build();
        var ex = await Assert.ThrowsAsync<PricingRuleException>(() =>
            service.CreateAsync(1, Reference(b => b.ChargeSetup = false), Admin));
        Assert.Equal("setup_override_required", ex.Code);

        var c = await service.CreateAsync(1, Reference(b => { b.ChargeSetup = false; b.ConfirmSetup = true; }), Admin);
        Assert.True(c.SetupOverrideConfirmed);
        _audit.Verify(a => a.LogAsync(1, "admin", 1, "SetupOverrideConfirmed", "UniversityContract", c.Id, "Uni 1",
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_SecondActiveContract_Is409()
    {
        var (service, _) = Build();
        await service.CreateAsync(1, Reference(), Admin);
        var ex = await Assert.ThrowsAsync<PricingRuleException>(() => service.CreateAsync(1, Reference(), Admin));
        Assert.Equal(409, ex.Status);
        Assert.Equal("active_contract_exists", ex.Code);

        // Another institution is independent.
        await service.CreateAsync(2, Reference(), Admin);
    }

    [Fact]
    public async Task CreateAsync_UnknownManualField_Is400()
    {
        var (service, _) = Build();
        var ex = await Assert.ThrowsAsync<PricingRuleException>(() =>
            service.CreateAsync(1, Reference(b => b.Manual = new() { "setupFee" }), Admin));
        Assert.Equal("invalid_manual_field", ex.Code);
    }

    [Fact]
    public async Task CreateAsync_PerStudentMode_IgnoresLicensedOptions()
    {
        var (service, _) = Build();
        var c = await service.CreateAsync(1, Reference(b =>
        {
            b.Mode = PricingModes.PerStudentUnlimited;
            b.PriceChatOnly = 6m; b.PriceBoth = 7m; b.MonthlyTotal = 48600m; b.ContractTotal = 583200m; b.CorrectionsIncluded = null;
        }), Admin);
        Assert.Null(c.MessageLimitPerStudent);
        Assert.Null(c.CorrectionsPerStudentPerYear);
        Assert.Null(c.CorrectionsIncluded);
        Assert.Equal(48600m, c.MonthlyTotal);
    }

    [Fact]
    public async Task CreateAsync_InstitutionCap_IsStored_AndFallsBackWithoutChatStudents()
    {
        var (service, _) = Build();
        var pooled = await service.CreateAsync(1, Reference(b => b.CapScope = MessageCapScopes.Institution), Admin);
        Assert.Equal(MessageCapScopes.Institution, pooled.MessageCapScope);
        Assert.Equal(15600m, pooled.MonthlyTotal); // same price under both caps

        var gradingOnly = await service.CreateAsync(2, Reference(b =>
        {
            b.Students = new StudentCounts(0, 0, 600); b.Limit = null; b.CapScope = MessageCapScopes.Institution;
            b.PriceChatOnly = null; b.PriceBoth = null; b.MonthlyTotal = 5952m; b.ContractTotal = 71424m; b.CorrectionsIncluded = 14400;
        }), Admin);
        Assert.Equal(MessageCapScopes.Student, gradingOnly.MessageCapScope);
        Assert.Equal(9.92m, gradingOnly.PriceGradingOnly);
    }

    [Fact]
    public async Task UpdateAsync_Recomputes_AndEndedContractIsLocked()
    {
        var (service, _) = Build();
        var c = await service.CreateAsync(1, Reference(), Admin);

        var updated = await service.UpdateAsync(1, c.Id, Reference(b =>
        {
            b.Corrections = 32; b.PriceBoth = 3.97m; b.MonthlyTotal = 15924m; b.ContractTotal = 191088m; b.CorrectionsIncluded = 19200;
        }), Admin);
        Assert.Equal(32, updated.CorrectionsPerStudentPerYear);
        Assert.Equal(19200, updated.CorrectionsIncluded);
        Assert.Equal(1, updated.UpdatedByUserId);

        await service.EndAsync(1, c.Id, "Fim do semestre", Admin);
        var ex = await Assert.ThrowsAsync<PricingRuleException>(() => service.UpdateAsync(1, c.Id, Reference(), Admin));
        Assert.Equal("contract_ended", ex.Code);

        // After ending, a new contract may be created.
        await service.CreateAsync(1, Reference(), Admin);
        Assert.Equal(2, (await service.ListAsync(1)).Count);
    }

    [Fact]
    public async Task AddCorrectionsTopUpAsync_PricesAt080_OnlyForActiveLicensed()
    {
        var (service, _) = Build();
        var licensed = await service.CreateAsync(1, Reference(), Admin);
        var topUp = await service.AddCorrectionsTopUpAsync(1, licensed.Id, 1000, "Semestre extra", Admin);
        Assert.Equal(800m, topUp.PriceBRL);
        Assert.Equal(1000, (await service.GetActiveAsync(1))!.TopUps.Sum(t => t.Quantity));

        var perStudent = await service.CreateAsync(2, Reference(b =>
        {
            b.Mode = PricingModes.PerStudentUnlimited;
            b.PriceChatOnly = null; b.PriceBoth = null; b.MonthlyTotal = null; b.ContractTotal = null; b.CorrectionsIncluded = null;
        }), Admin);
        var ex = await Assert.ThrowsAsync<PricingRuleException>(() =>
            service.AddCorrectionsTopUpAsync(2, perStudent.Id, 10, null, Admin));
        Assert.Equal("top_up_not_allowed", ex.Code);
    }

    [Fact]
    public async Task GetModesAsync_DefaultsToPerStudent_WithoutContract()
    {
        var (service, _) = Build();
        await service.CreateAsync(1, Reference(), Admin);

        var modes = await service.GetModesAsync(new[] { 1, 2 }, Admin);
        Assert.Equal((PricingModes.Licensed, true), modes[1]);
        Assert.Equal((PricingModes.PerStudentUnlimited, false), modes[2]);
    }

    [Fact]
    public async Task StaffOfAnotherInstitution_CannotWorkOnContracts()
    {
        var (service, _) = Build(TenantTestSupport.Staff(2));
        await Assert.ThrowsAsync<TenantViolationException>(() => service.CreateAsync(1, Reference(), Admin));
    }

    [Fact]
    public async Task UnknownUniversity_IsNotFound()
    {
        var (service, _) = Build();
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.CreateAsync(99, Reference(), Admin));
    }
}
