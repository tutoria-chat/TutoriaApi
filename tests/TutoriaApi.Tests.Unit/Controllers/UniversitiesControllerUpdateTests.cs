using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Pricing;
using TutoriaApi.Web.API.Controllers;
using TutoriaApi.Web.API.DTOs;
using Xunit;

namespace TutoriaApi.Tests.Unit.Controllers;

/// <summary>Create takes the module toggles and daily limit; PUT keeps whatever the request leaves out.</summary>
public class UniversitiesControllerUpdateTests
{
    private readonly Mock<IUniversityService> _universities = new();
    private readonly Mock<IUniversityContractService> _contracts = new();
    private readonly Mock<ICurrentUserService> _currentUser = new();
    private readonly UniversitiesController _controller;

    private static readonly User Admin = new()
    {
        UserId = 1, Username = "admin", FirstName = "Ada", LastName = "Admin", Email = "a@x", UserType = "super_admin",
    };

    public UniversitiesControllerUpdateTests()
    {
        _currentUser.Setup(c => c.GetCurrentUser()).Returns(Admin);
        _controller = new UniversitiesController(_universities.Object, Mock.Of<IStudentService>(), _currentUser.Object,
            Mock.Of<IUniversityPersonalizationService>(), Mock.Of<IMajorService>(), Mock.Of<IGradingModeService>(),
            _contracts.Object, NullLogger<UniversitiesController>.Instance);
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "super_admin") }, "Test")),
            },
        };
    }

    [Fact]
    public async Task Update_TogglesNotSent_KeepTheirCurrentValues()
    {
        var existing = new University
        {
            Id = 4, Name = "Unifor", Code = "UNIFOR", HasExams = true, HasAssignments = true, HasAIQuizzes = true,
            HasTutorChat = false, DailyChatMessageLimit = 40, SubscriptionTier = 2, IsEnterprise = true,
        };
        _universities.Setup(s => s.GetByIdAsync(4)).ReturnsAsync(existing);
        University? sent = null;
        _universities.Setup(s => s.UpdateAsync(4, It.IsAny<University>(), Admin))
            .Callback<int, University, User>((_, u, _) => sent = u)
            .ReturnsAsync(existing);

        var result = await _controller.UpdateUniversity(4, new UniversityUpdateRequest { Description = "nova" });

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.NotNull(sent);
        Assert.Equal("Unifor", sent!.Name);
        Assert.Equal("UNIFOR", sent.Code);
        Assert.True(sent.HasExams);
        Assert.True(sent.HasAssignments);
        Assert.True(sent.HasAIQuizzes);
        Assert.False(sent.HasTutorChat);
        Assert.Equal(40, sent.DailyChatMessageLimit);
        Assert.Equal(2, sent.SubscriptionTier);
        Assert.True(sent.IsEnterprise);
    }

    [Fact]
    public async Task Update_TogglesSent_AreApplied()
    {
        var existing = new University { Id = 4, Name = "Unifor", Code = "UNIFOR", HasExams = true };
        _universities.Setup(s => s.GetByIdAsync(4)).ReturnsAsync(existing);
        University? sent = null;
        _universities.Setup(s => s.UpdateAsync(4, It.IsAny<University>(), Admin))
            .Callback<int, University, User>((_, u, _) => sent = u)
            .ReturnsAsync(existing);

        await _controller.UpdateUniversity(4, new UniversityUpdateRequest { HasExams = false, DailyChatMessageLimit = 20 });

        Assert.False(sent!.HasExams);
        Assert.Equal(20, sent.DailyChatMessageLimit);
    }

    [Fact]
    public async Task Update_UnknownUniversity_Is404()
    {
        _universities.Setup(s => s.GetByIdAsync(9)).ReturnsAsync((University?)null);
        Assert.IsType<NotFoundObjectResult>((await _controller.UpdateUniversity(9, new UniversityUpdateRequest())).Result);
    }

    [Fact]
    public async Task Create_TakesModuleTogglesAndDailyLimit()
    {
        University? sent = null;
        _universities.Setup(s => s.CreateAsync(It.IsAny<University>(), Admin))
            .Callback<University, User>((u, _) => sent = u)
            .ReturnsAsync((University u, User _) => { u.Id = 10; return u; });

        await _controller.CreateUniversity(new UniversityCreateRequest
        {
            Name = "Nova", Code = "NOVA", HasTutorChat = false, HasExams = true, HasAssignments = true, HasAIQuizzes = true,
            DailyChatMessageLimit = 30,
        });

        Assert.NotNull(sent);
        Assert.False(sent!.HasTutorChat);
        Assert.True(sent.HasExams);
        Assert.True(sent.HasAssignments);
        Assert.True(sent.HasAIQuizzes);
        Assert.Equal(30, sent.DailyChatMessageLimit);
    }

    [Fact]
    public async Task List_ShowsThePricingMode()
    {
        _universities.Setup(s => s.GetPagedAsync(null, 1, 10))
            .ReturnsAsync((new[] { new University { Id = 1, Name = "A", Code = "A" }, new University { Id = 2, Name = "B", Code = "B" } }, 2));
        _contracts.Setup(c => c.GetModesAsync(It.IsAny<IReadOnlyCollection<int>>(), Admin))
            .ReturnsAsync(new Dictionary<int, (string, bool)>
            {
                [1] = (PricingModes.Licensed, true),
                [2] = (PricingModes.PerStudentUnlimited, false),
            });

        var ok = Assert.IsType<OkObjectResult>((await _controller.GetUniversities()).Result);
        var page = Assert.IsType<PaginatedResponse<UniversityDto>>(ok.Value);
        Assert.Equal(PricingModes.Licensed, page.Items.Single(u => u.Id == 1).PricingMode);
        Assert.True(page.Items.Single(u => u.Id == 1).HasContract);
        Assert.Equal(PricingModes.PerStudentUnlimited, page.Items.Single(u => u.Id == 2).PricingMode);
    }

    [Fact]
    public async Task List_ModeLookupFails_StillReturnsTheList()
    {
        _universities.Setup(s => s.GetPagedAsync(null, 1, 10))
            .ReturnsAsync((new[] { new University { Id = 1, Name = "A", Code = "A" } }, 1));
        _contracts.Setup(c => c.GetModesAsync(It.IsAny<IReadOnlyCollection<int>>(), Admin)).ThrowsAsync(new Exception("db"));

        var ok = Assert.IsType<OkObjectResult>((await _controller.GetUniversities()).Result);
        Assert.Equal(PricingModes.PerStudentUnlimited, Assert.IsType<PaginatedResponse<UniversityDto>>(ok.Value).Items[0].PricingMode);
    }
}
