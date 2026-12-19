using System.Text.Json;
using Microsoft.EntityFrameworkCore;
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

public class PricingSimulationServiceTests
{
    private readonly Mock<IUniversityRepository> _universities = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly PricingSimulationService _service;

    private static readonly User Admin = new()
    {
        UserId = 1, Username = "admin", FirstName = "Ada", LastName = "Admin", Email = "a@x", UserType = UserTypes.SuperAdmin,
    };

    private static readonly SimulationInput Reference = new(new StudentCounts(7400, 600, 0), 12);

    public PricingSimulationServiceTests()
    {
        _universities.Setup(r => r.GetByIdAsync(1)).ReturnsAsync(new University { Id = 1, Name = "Unifor", Code = "UNIFOR" });
        var db = new TutoriaDbContext(new DbContextOptionsBuilder<TutoriaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, TenantTestSupport.SuperAdmin());
        _service = new PricingSimulationService(new PricingSimulationRepository(db), _universities.Object, _audit.Object);
    }

    [Fact]
    public void Simulate_DefaultView_HidesInternals()
    {
        var r = _service.Simulate(Reference, includeInternal: false);
        Assert.All(r.Licensed, s => Assert.Null(s.Blocks));
        Assert.Null(r.PerStudent.Minimums);

        var internalView = _service.Simulate(Reference, includeInternal: true);
        Assert.Equal(0.63m, internalView.Licensed[0].Blocks!.Platform);
    }

    [Fact]
    public void GetCatalog_HasTheV3Options()
    {
        var c = _service.GetCatalog();
        Assert.Equal("v3", c.Version);
        Assert.Equal(new[] { 50, 100, 200 }, c.MessageOptions.Select(o => o.Limit));
        Assert.Equal(new[] { 16, 24, 32, 48, 60 }, c.CorrectionOptions.Select(o => o.PerYear));
        Assert.Equal(1.60m, c.CorrectionOptions.Single(o => o.PerYear == 24).Block);
        Assert.Equal(new CorrectionLimits(3, 7), c.LicensedCorrectionLimits);
        Assert.Equal(new CorrectionLimits(6, 15), c.PerStudentCorrectionLimits);
        Assert.Equal(10, c.MaxOpenQuestionsPerTest);
    }

    [Fact]
    public async Task CreateAsync_UsesUniversityName_AndRecomputesResults()
    {
        var s = await _service.CreateAsync(new SimulationCommand
        {
            UniversityId = 1,
            Input = Reference,
            SelectedScenarios = new[] { PricingCalculator.LicensedKey(100, 24), PricingCalculator.PerStudentKey },
        }, Admin);

        Assert.Equal("Unifor", s.InstitutionName);
        Assert.Equal("v3", s.PricingVersion);
        Assert.Equal("Ada Admin", s.CreatedByName);
        var results = JsonSerializer.Deserialize<SimulationResult>(s.ResultsJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(15600m, results.Licensed.Single(x => x.Key == PricingCalculator.LicensedKey(100, 24)).MonthlyTotal);
        _audit.Verify(a => a.LogAsync(1, "admin", 1, "Create", "PricingSimulation", s.Id, "Unifor",
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_Prospect_NeedsAName()
    {
        var ex = await Assert.ThrowsAsync<PricingRuleException>(() =>
            _service.CreateAsync(new SimulationCommand { Input = Reference }, Admin));
        Assert.Equal("institution_required", ex.Code);

        var s = await _service.CreateAsync(new SimulationCommand { InstitutionName = "  Faculdade Nova ", Input = Reference }, Admin);
        Assert.Equal("Faculdade Nova", s.InstitutionName);
        Assert.Null(s.UniversityId);
    }

    [Fact]
    public async Task CreateAsync_RefusesInvalidOrTooManyScenarios()
    {
        var invalid = await Assert.ThrowsAsync<PricingRuleException>(() => _service.CreateAsync(new SimulationCommand
        {
            InstitutionName = "X", Input = new SimulationInput(new StudentCounts(0, 0, 600), 12),
            SelectedScenarios = new[] { PricingCalculator.LicensedKey(100, 24) }, // no chat students: no message axis
        }, Admin));
        Assert.Equal("invalid_scenario", invalid.Code);

        var tooMany = await Assert.ThrowsAsync<PricingRuleException>(() => _service.CreateAsync(new SimulationCommand
        {
            InstitutionName = "X", Input = Reference,
            SelectedScenarios = new[] { "per_student", "licensed:50:16", "licensed:50:24", "licensed:100:24", "licensed:200:48" },
        }, Admin));
        Assert.Equal("too_many_scenarios", tooMany.Code);
    }

    [Fact]
    public async Task UpdateDuplicateDelete_Work()
    {
        var s = await _service.CreateAsync(new SimulationCommand { InstitutionName = "A", Input = Reference }, Admin);

        var updated = await _service.UpdateAsync(s.Id, new SimulationCommand
        {
            InstitutionName = "A", Input = Reference with { LengthMonths = 6 },
        }, Admin);
        Assert.Contains("\"lengthMonths\":6", updated.InputsJson);

        var copy = await _service.DuplicateAsync(s.Id, Admin);
        Assert.NotEqual(s.Id, copy.Id);
        Assert.Equal("A", copy.InstitutionName);
        Assert.Contains("\"lengthMonths\":6", copy.InputsJson);

        Assert.True(await _service.DeleteAsync(s.Id, Admin));
        Assert.False(await _service.DeleteAsync(s.Id, Admin));
        Assert.Null(await _service.GetAsync(s.Id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.DuplicateAsync(s.Id, Admin));
    }

    [Fact]
    public async Task SavedNegotiatedPrices_RoundTrip()
    {
        var input = Reference with
        {
            Negotiated = new Dictionary<string, NegotiatedPrices> { ["licensed:100:24"] = new(1.70m, null, null) },
        };
        var s = await _service.CreateAsync(new SimulationCommand { InstitutionName = "A", Input = input }, Admin);
        var copy = await _service.DuplicateAsync(s.Id, Admin);
        var results = JsonSerializer.Deserialize<SimulationResult>(copy.ResultsJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(1.70m, results.Licensed.Single(x => x.Key == "licensed:100:24").Prices.ChatOnly);
    }
}
