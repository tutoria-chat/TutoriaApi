using Microsoft.AspNetCore.Mvc;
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

public class CorrectionsControllerTests
{
    private static readonly User Admin = new()
    {
        UserId = 1, Username = "admin", FirstName = "Ada", LastName = "Admin", Email = "a@x", UserType = UserTypes.SuperAdmin,
    };

    private readonly Mock<ICorrectionService> _corrections = new();
    private readonly Mock<ICurrentUserService> _currentUser = new();

    public CorrectionsControllerTests()
    {
        _currentUser.Setup(c => c.GetCurrentUser()).Returns(Admin);
    }

    private CorrectionsController Controller() => new(_corrections.Object, _currentUser.Object, NullLogger<CorrectionsController>.Instance);

    [Fact]
    public async Task Overview_MapsLimitsBalanceAndQuizzes()
    {
        _corrections.Setup(c => c.GetOverviewAsync(1)).ReturnsAsync(new CorrectionOverview(PricingModes.Licensed,
            CorrectionRules.LicensedLimits, new CorrectionBalance(3, 100, 10, 20, 90),
            new[] { new QuizCorrectionSummary("moodle", "course:9/quiz:55", 9, "Cálculo", "55", 20, 20, 1, null) }));

        var dto = Assert.IsType<CorrectionOverviewDto>(Assert.IsType<OkObjectResult>((await Controller().Overview(1)).Result).Value);
        Assert.Equal(new CorrectionLimitsDto(3, 7), dto.Limits);
        Assert.Equal(90, dto.Balance!.Left);
        Assert.Equal("Cálculo", Assert.Single(dto.Quizzes).CourseName);
    }

    [Fact]
    public async Task Overview_UnknownUniversity_Returns404()
    {
        _corrections.Setup(c => c.GetOverviewAsync(5)).ThrowsAsync(new KeyNotFoundException());
        Assert.IsType<NotFoundObjectResult>((await Controller().Overview(5)).Result);
    }

    [Fact]
    public async Task Tests_NeedSourceAndQuiz()
    {
        Assert.IsType<BadRequestObjectResult>((await Controller().Tests(1, "", "")).Result);
    }

    [Fact]
    public async Task Tests_MarkTestsAtTheirLimit()
    {
        _corrections.Setup(c => c.GetQuizUsageAsync(1, "moodle", "course:9/quiz:55")).ReturnsAsync(new QuizCorrectionUsage(
            null, CorrectionRules.LicensedLimits, null, new[]
            {
                new TestCorrectionUsage(1, "course:9/quiz:55", "attempt:1", "Ana", 3, 3, true, null, DateTime.UtcNow, 0, null),
                new TestCorrectionUsage(2, "course:9/quiz:55", "attempt:2", "Bia", 1, 1, true, null, null, 0, null),
            }));
        var dto = Assert.IsType<CorrectionTestsDto>(Assert.IsType<OkObjectResult>(
            (await Controller().Tests(1, "moodle", "course:9/quiz:55")).Result).Value);
        Assert.Equal(new[] { true, false }, dto.Tests.Select(t => t.AtLimit));
    }

    [Fact]
    public async Task Reset_PassesTheReasonAndTheUser()
    {
        _corrections.Setup(c => c.ResetAsync(1, "moodle", "course:9/quiz:55", "attempt:1", "pedido do professor", Admin)).ReturnsAsync(1);
        var result = await Controller().Reset(1, new ResetCorrectionsRequest
        {
            Source = "moodle", QuizKey = "course:9/quiz:55", AttemptKey = "attempt:1", Reason = "pedido do professor",
        });
        Assert.IsType<OkObjectResult>(result);
    }

    [Fact]
    public async Task Reset_RefusalKeepsItsCode()
    {
        _corrections.Setup(c => c.ResetAsync(1, It.IsAny<string>(), It.IsAny<string>(), null, It.IsAny<string>(), Admin))
            .ThrowsAsync(new ApiErrorException(400, "reason_required", "Informe o motivo"));
        var obj = Assert.IsType<ObjectResult>(await Controller().Reset(1, new ResetCorrectionsRequest
        {
            Source = "moodle", QuizKey = "q", Reason = "x",
        }));
        Assert.Equal(400, obj.StatusCode);
    }

    [Fact]
    public async Task ExternalStart_Refused_Returns429WithSkippedTests()
    {
        var jobs = new Mock<IGradingJobService>();
        jobs.Setup(j => j.CreateExternalJobAsync(1, 9, It.IsAny<Stream>(), null, null, null, false))
            .ThrowsAsync(new PricingRuleException(429, CorrectionSkipReasons.AllowanceExhausted, "acabou",
                new { skipped = new[] { "attempt:1" } }));
        var controller = new ExternalGradingController(jobs.Object, new Mock<IGradingModeService>().Object,
            NullLogger<ExternalGradingController>.Instance, _corrections.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() },
        };
        controller.HttpContext.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("[{}]"));

        var obj = Assert.IsType<ObjectResult>(await controller.StartGrading(1, 9));
        Assert.Equal(429, obj.StatusCode);
        Assert.Contains("correction_allowance_exhausted", obj.Value!.ToString());
    }

    [Fact]
    public async Task ExternalCorrections_ShowLimitsBalanceAndTests()
    {
        _corrections.Setup(c => c.GetExternalQuizUsageAsync(1, 900, 55)).ReturnsAsync(new QuizCorrectionUsage(
            PricingModes.PerStudentUnlimited, CorrectionRules.PerStudentLimits, null, new[]
            {
                new TestCorrectionUsage(1, "course:9/quiz:55", "attempt:77", "Ana", 6, 6, true, null, DateTime.UtcNow, 0, null),
            }));
        var controller = new ExternalGradingController(new Mock<IGradingJobService>().Object, new Mock<IGradingModeService>().Object,
            NullLogger<ExternalGradingController>.Instance, _corrections.Object);
        var ok = Assert.IsType<OkObjectResult>(await controller.GetCorrections(1, 900, 55));
        var text = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        Assert.Contains("\"perDay\":6", text);
        Assert.Contains("\"attempt\":\"77\"", text);
        Assert.Contains("\"atLimit\":true", text);
        Assert.Contains("\"balance\":null", text);
    }
}
