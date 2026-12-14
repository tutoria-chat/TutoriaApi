using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.DTOs;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.Controllers;
using Xunit;

namespace TutoriaApi.Tests.Unit.Controllers;

public class StaffControllerTests
{
    private readonly Mock<IStaffWorkspaceService> _service = new();
    private readonly Mock<ICurrentUserService> _user = new();
    private readonly StaffController _controller;

    private static readonly User Professor = new()
    {
        UserId = 2, Username = "p", Email = "p@t.com", FirstName = "P", LastName = "R", UserType = "professor", UniversityId = 1,
    };

    public StaffControllerTests()
    {
        _user.Setup(u => u.GetCurrentUser()).Returns(Professor);
        _controller = new StaffController(_service.Object, _user.Object, Mock.Of<ILogger<StaffController>>());
    }

    private static int? Status(IActionResult result) => result switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => null,
    };

    [Fact]
    public async Task GetHome_ReturnsOk()
    {
        var home = new StaffHomeResponse { PendingReviewsTotal = 3 };
        _service.Setup(s => s.GetHomeAsync(Professor, 4)).ReturnsAsync(home);

        var ok = Assert.IsType<OkObjectResult>(await _controller.GetHome(4));
        Assert.Same(home, ok.Value);
    }

    [Fact]
    public async Task GetHome_Unexpected_Returns500()
    {
        _service.Setup(s => s.GetHomeAsync(Professor, null)).ThrowsAsync(new Exception("db"));
        Assert.Equal(500, Status(await _controller.GetHome(null)));
    }

    [Fact]
    public async Task GetCorrections_ReturnsOk()
    {
        var page = new StaffCorrectionsResponse { Total = 1, Page = 1, Size = 20 };
        _service.Setup(s => s.GetCorrectionsAsync(Professor, null, 5, "appeal", 1, 20)).ReturnsAsync(page);

        var ok = Assert.IsType<OkObjectResult>(await _controller.GetCorrections(5, "appeal", 1, 20));
        Assert.Same(page, ok.Value);
    }

    [Fact]
    public async Task GetCorrections_InvalidKind_Returns400()
    {
        _service.Setup(s => s.GetCorrectionsAsync(Professor, null, null, "x", 1, 20)).ThrowsAsync(new ArgumentException("Tipo inválido"));
        Assert.Equal(400, Status(await _controller.GetCorrections(null, "x", 1, 20)));
    }

    [Fact]
    public async Task GetCorrections_CourseOutOfReach_Returns403()
    {
        _service.Setup(s => s.GetCorrectionsAsync(Professor, null, 9, null, 1, 20)).ThrowsAsync(new UnauthorizedAccessException());
        Assert.Equal(403, Status(await _controller.GetCorrections(9, null, 1, 20)));
    }

    [Fact]
    public async Task GetCorrections_CourseMissing_Returns404()
    {
        _service.Setup(s => s.GetCorrectionsAsync(Professor, null, 9, null, 1, 20)).ThrowsAsync(new KeyNotFoundException());
        Assert.Equal(404, Status(await _controller.GetCorrections(9, null, 1, 20)));
    }

    [Fact]
    public async Task GetCorrections_Unexpected_Returns500()
    {
        _service.Setup(s => s.GetCorrectionsAsync(Professor, null, null, null, 1, 20)).ThrowsAsync(new Exception("db"));
        Assert.Equal(500, Status(await _controller.GetCorrections(null, null, 1, 20)));
    }
}
