using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Pricing;
using TutoriaApi.Web.API.Controllers;
using TutoriaApi.Web.API.DTOs;
using Xunit;

namespace TutoriaApi.Tests.Unit.Controllers;

public class PricingControllersTests
{
    private static readonly User Admin = new()
    {
        UserId = 1, Username = "admin", FirstName = "Ada", LastName = "Admin", Email = "a@x", UserType = UserTypes.SuperAdmin,
    };

    private readonly Mock<IPricingSimulationService> _pricing = new();
    private readonly Mock<IUniversityContractService> _contracts = new();
    private readonly Mock<ICurrentUserService> _currentUser = new();

    public PricingControllersTests()
    {
        _currentUser.Setup(c => c.GetCurrentUser()).Returns(Admin);
    }

    private PricingController Pricing() => new(_pricing.Object, _currentUser.Object, NullLogger<PricingController>.Instance);

    private UniversityContractsController Contracts()
        => new(_contracts.Object, _currentUser.Object, NullLogger<UniversityContractsController>.Instance);

    [Fact]
    public void Simulate_PassesInputsAndVisibility()
    {
        var real = PricingCalculator.Simulate(new SimulationInput(new StudentCounts(7400, 600, 0), 12));
        _pricing.Setup(p => p.Simulate(It.IsAny<SimulationInput>(), false)).Returns(real);

        var result = Pricing().Simulate(new SimulateRequest { ChatOnlyStudents = 7400, BothStudents = 600, LengthMonths = 12 });

        Assert.IsType<OkObjectResult>(result.Result);
        _pricing.Verify(p => p.Simulate(It.Is<SimulationInput>(i =>
            i.Students == new StudentCounts(7400, 600, 0) && i.LengthMonths == 12 && i.ChargeSetup), false), Times.Once);
    }

    [Fact]
    public void Simulate_InvalidInput_ReturnsCodeAndMessage()
    {
        _pricing.Setup(p => p.Simulate(It.IsAny<SimulationInput>(), It.IsAny<bool>()))
            .Throws(new ApiErrorException(400, "invalid_pricing_input", "Informe pelo menos um aluno."));

        var result = Pricing().Simulate(new SimulateRequest());

        var obj = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(400, obj.StatusCode);
        Assert.Contains("invalid_pricing_input", obj.Value!.ToString());
    }

    [Fact]
    public void Simulate_UnexpectedError_Is500()
    {
        _pricing.Setup(p => p.Simulate(It.IsAny<SimulationInput>(), It.IsAny<bool>())).Throws(new Exception("boom"));
        var obj = Assert.IsType<ObjectResult>(Pricing().Simulate(new SimulateRequest()).Result);
        Assert.Equal(500, obj.StatusCode);
    }

    [Fact]
    public async Task GetSimulation_Missing_Is404()
    {
        _pricing.Setup(p => p.GetAsync(5)).ReturnsAsync((PricingSimulation?)null);
        Assert.IsType<NotFoundObjectResult>((await Pricing().Get(5)).Result);
    }

    [Fact]
    public async Task GetSimulation_RedactsByDefault()
    {
        var result = PricingCalculator.Simulate(new SimulationInput(new StudentCounts(7400, 600, 0), 12));
        var json = System.Text.Json.JsonSerializer.Serialize(result,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        _pricing.Setup(p => p.GetAsync(5)).ReturnsAsync(new PricingSimulation
        {
            Id = 5, Number = 12, InstitutionName = "Unifor", InputsJson = "{}", ResultsJson = json, SelectedScenariosJson = "[\"per_student\"]",
        });

        var ok = Assert.IsType<OkObjectResult>((await Pricing().Get(5)).Result);
        var dto = Assert.IsType<PricingSimulationDto>(ok.Value);
        Assert.Equal(12, dto.Number);
        Assert.All(dto.Results!.Licensed, s => Assert.Null(s.Blocks));
        Assert.Equal(new[] { "per_student" }, dto.SelectedScenarios);

        var internalOk = Assert.IsType<OkObjectResult>((await Pricing().Get(5, includeInternal: true)).Result);
        Assert.NotNull(Assert.IsType<PricingSimulationDto>(internalOk.Value).Results!.Licensed[0].Blocks);
    }

    [Fact]
    public async Task DeleteSimulation_NotFound_Is404()
    {
        _pricing.Setup(p => p.DeleteAsync(5, Admin)).ReturnsAsync(false);
        Assert.IsType<NotFoundObjectResult>(await Pricing().Delete(5));
    }

    [Fact]
    public async Task CreateContract_RefusalCarriesCodeAndDetails()
    {
        _contracts.Setup(c => c.CreateAsync(1, It.IsAny<ContractCommand>(), Admin))
            .ThrowsAsync(new PricingRuleException(400, "below_minimum", "Abaixo do mínimo.", new { minimumMonthly = 10m }));

        var obj = Assert.IsType<ObjectResult>((await Contracts().Create(1, new ContractRequest())).Result);
        Assert.Equal(400, obj.StatusCode);
        Assert.Contains("below_minimum", obj.Value!.ToString());
        Assert.Contains("minimumMonthly", obj.Value!.ToString());
    }

    [Fact]
    public async Task CreateContract_ActiveExists_Is409()
    {
        _contracts.Setup(c => c.CreateAsync(1, It.IsAny<ContractCommand>(), Admin))
            .ThrowsAsync(new PricingRuleException(409, "active_contract_exists", "Já existe."));
        var obj = Assert.IsType<ObjectResult>((await Contracts().Create(1, new ContractRequest())).Result);
        Assert.Equal(409, obj.StatusCode);
    }

    [Fact]
    public async Task CreateContract_MapsTheRequest()
    {
        _contracts.Setup(c => c.CreateAsync(1, It.IsAny<ContractCommand>(), Admin))
            .ReturnsAsync(new UniversityContract { Id = 3, UniversityId = 1, PricingMode = PricingModes.Licensed });

        var result = await Contracts().Create(1, new ContractRequest
        {
            PricingMode = PricingModes.Licensed, ChatOnlyStudents = 7400, BothStudents = 600, MessageLimitPerStudent = 100,
            MessageCapScope = MessageCapScopes.Institution, CorrectionsPerStudentPerYear = 24, LengthMonths = 12,
            ManualFields = new() { ContractManualFields.PriceBoth }, PriceBoth = 3.50m, ConfirmBelowMinimum = true,
        });

        Assert.Equal(201, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        _contracts.Verify(c => c.CreateAsync(1, It.Is<ContractCommand>(cmd =>
            cmd.Students == new StudentCounts(7400, 600, 0) && cmd.MessageCapScope == MessageCapScopes.Institution
            && cmd.ManualFields.Contains(ContractManualFields.PriceBoth) && cmd.PriceBoth == 3.50m
            && cmd.ConfirmBelowMinimum), Admin), Times.Once);
    }

    [Fact]
    public async Task ListContracts_UnknownUniversity_Is404()
    {
        _contracts.Setup(c => c.ListAsync(9)).ThrowsAsync(new KeyNotFoundException("University not found"));
        Assert.IsType<NotFoundObjectResult>((await Contracts().List(9)).Result);
    }

    [Fact]
    public async Task TopUp_NotAllowed_Is409()
    {
        _contracts.Setup(c => c.AddCorrectionsTopUpAsync(1, 3, 10, null, Admin))
            .ThrowsAsync(new PricingRuleException(409, "top_up_not_allowed", "Não."));
        var obj = Assert.IsType<ObjectResult>((await Contracts().TopUp(1, 3, new CorrectionsTopUpRequest { Quantity = 10 })).Result);
        Assert.Equal(409, obj.StatusCode);
    }

    [Fact]
    public void Endpoints_AreSuperAdminOnly()
    {
        foreach (var type in new[] { typeof(PricingController), typeof(UniversityContractsController) })
        {
            var attr = type.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true)
                .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single();
            Assert.Equal("SuperAdminOnly", attr.Policy);
        }
    }
}
