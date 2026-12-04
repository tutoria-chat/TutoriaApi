using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.Controllers;
using Xunit;

namespace TutoriaApi.Tests.Unit.Controllers;

/// <summary>Re-analysis limits: the plugin's usage/429 paths and the staff-only controller.</summary>
public class GradingLimitsControllerTests
{
    private readonly Mock<IGradingJobService> _jobs = new();
    private readonly Mock<IGradingLimitService> _limits = new();
    private readonly Mock<ICurrentUserService> _user = new();
    private readonly Mock<IAuditLogService> _audit = new();

    private ExternalGradingController External(string body = "[]")
    {
        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        return new ExternalGradingController(_jobs.Object, Mock.Of<IGradingModeService>(),
            Mock.Of<ILogger<ExternalGradingController>>(), _limits.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
    }

    private GradingLimitsController Staff()
    {
        _user.Setup(u => u.GetCurrentUser()).Returns(new User { UserId = 1, Username = "admin", Email = "a@x", FirstName = "A", LastName = "B", UserType = "super_admin" });
        return new GradingLimitsController(_limits.Object, _user.Object, _audit.Object, Mock.Of<ILogger<GradingLimitsController>>());
    }

    [Fact]
    public async Task StartGrading_LimitExceeded_Returns429WithMessage()
    {
        _jobs.Setup(j => j.CreateExternalJobAsync(1, 9, It.IsAny<Stream>(), null, null, null, false))
            .ThrowsAsync(new GradingLimitExceededException("Limite diário atingido"));
        var result = Assert.IsType<ObjectResult>(await External("[{}]").StartGrading(1, 9));
        Assert.Equal(429, result.StatusCode);
    }

    [Fact]
    public async Task GetUsage_MissingQuiz_ReturnsBadRequest()
    {
        Assert.IsType<BadRequestObjectResult>(await External().GetUsage(1, 9, 0));
    }

    [Fact]
    public async Task GetUsage_Ok_ReturnsCounts()
    {
        _limits.Setup(l => l.GetQuizUsageAsync(1, 9, 77))
            .ReturnsAsync(new GradingQuizUsage(9, 77, null, 4, 1, 3, 3, 10, 0, 120, DateTime.UtcNow, null));
        var ok = Assert.IsType<OkObjectResult>(await External().GetUsage(1, 9, 77));
        Assert.Equal(3, ok.Value!.GetType().GetProperty("reanalysesTotal")!.GetValue(ok.Value));
    }

    [Fact]
    public async Task GetUsage_UnknownUniversity_Returns404()
    {
        _limits.Setup(l => l.GetQuizUsageAsync(1, 9, 77)).ThrowsAsync(new KeyNotFoundException("University not found"));
        Assert.IsType<NotFoundObjectResult>(await External().GetUsage(1, 9, 77));
    }

    [Fact]
    public async Task Update_InvalidLimits_ReturnsBadRequest()
    {
        _limits.Setup(l => l.SetLimitsAsync(1, 0, 10)).ThrowsAsync(new ArgumentException("Daily limit must be between 1 and 50"));
        Assert.IsType<BadRequestObjectResult>(await Staff().Update(1, new GradingLimitsUpdateRequest { DailyLimit = 0, TotalLimit = 10 }));
    }

    [Fact]
    public async Task Update_Valid_AuditsAndReturnsNoContent()
    {
        Assert.IsType<NoContentResult>(await Staff().Update(1, new GradingLimitsUpdateRequest { DailyLimit = 3, TotalLimit = 10 }));
        _audit.Verify(a => a.LogAsync(1, "admin", 1, "Update", "GradingLimits", 1, null,
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
    }

    [Fact]
    public async Task Grant_Valid_ReturnsId()
    {
        _limits.Setup(l => l.GrantExtraAsync(1, 9, 77, 5, 100m, null, 1))
            .ReturnsAsync(new GradingExtraAllowance { Id = 4, ExtraReanalyses = 5 });
        var ok = Assert.IsType<OkObjectResult>(await Staff().Grant(1, new GradingExtraGrantRequest
        {
            ExternalCourseId = 9, QuizCmid = 77, ExtraReanalyses = 5, PriceBRL = 100m,
        }));
        Assert.Equal(4, ok.Value!.GetType().GetProperty("Id")!.GetValue(ok.Value));
    }

    [Fact]
    public async Task DeleteExtra_NotFound_Returns404()
    {
        _limits.Setup(l => l.DeleteExtraAsync(1, 8)).ReturnsAsync(false);
        Assert.IsType<NotFoundObjectResult>(await Staff().DeleteExtra(1, 8));
    }

    [Fact]
    public async Task Get_UnknownUniversity_Returns404()
    {
        _limits.Setup(l => l.GetOverviewAsync(99)).ThrowsAsync(new KeyNotFoundException());
        Assert.IsType<NotFoundObjectResult>(await Staff().Get(99));
    }
}
