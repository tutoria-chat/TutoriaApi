using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Pricing;
using TutoriaApi.Web.API.Controllers;
using TutoriaApi.Web.API.DTOs;
using Xunit;

namespace TutoriaApi.Tests.Unit.Controllers;

public class UniversityUsageControllerTests
{
    private readonly Mock<IUsageService> _usage = new();

    private UniversityUsageController Controller() => new(_usage.Object, NullLogger<UniversityUsageController>.Instance);

    private static UniversityUsageView View() => new(1, PricingModes.Licensed,
        new UsageContractView(3, new DateTime(2027, 1, 1), new DateTime(2028, 1, 1), 12, new StudentCounts(10, 0, 0),
            new TypePrices(1.83m, 0, 0), 18.30m),
        new UsageChatView(new DateOnly(2027, 3, 1), 40, 50, MessageCapScopes.Student, 8, 10, 1, null, null, new DateOnly(2027, 4, 1)),
        new UsageCorrectionsView(CorrectionRules.LicensedLimits, 10, new CorrectionBalance(3, 1000, 100, 800, 300),
            new DateOnly(2027, 4, 9), false),
        new[] { UsageAlertCodes.CorrectionsLow });

    [Fact]
    public async Task Get_MapsWithoutFormulaOrPercentages()
    {
        _usage.Setup(u => u.GetUsageAsync(1)).ReturnsAsync(View());
        var dto = Assert.IsType<UniversityUsageDto>(Assert.IsType<OkObjectResult>((await Controller().Get(1)).Result).Value);
        Assert.Equal(new UsageBalanceDto(1100, 800, 300), dto.Corrections.Balance);
        Assert.Equal("2027-04-09", dto.Corrections.RunOutDate);
        Assert.Equal("2027-03", dto.Chat.Month);
        var json = System.Text.Json.JsonSerializer.Serialize(dto);
        Assert.DoesNotContain("percent", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("block", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("minimum", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Get_OtherInstitution_Is403_Unknown_Is404()
    {
        _usage.Setup(u => u.GetUsageAsync(2)).ThrowsAsync(new TenantViolationException("no"));
        _usage.Setup(u => u.GetUsageAsync(9)).ThrowsAsync(new KeyNotFoundException());
        Assert.Equal(403, Assert.IsType<ObjectResult>((await Controller().Get(2)).Result).StatusCode);
        Assert.IsType<NotFoundObjectResult>((await Controller().Get(9)).Result);
    }
}
