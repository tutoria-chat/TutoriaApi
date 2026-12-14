using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.Controllers;
using TutoriaApi.Web.API.DTOs;
using Xunit;

namespace TutoriaApi.Tests.Unit.Controllers;

/// <summary>
/// An empty module prompt means "use the course-wide instructions": allowed on create (empty or missing)
/// and on update (""), while a missing prompt on update keeps the stored one.
/// </summary>
public class ModulesControllerPromptTests
{
    private readonly Mock<IModuleService> _moduleService = new();
    private readonly Mock<ICourseRepository> _courseRepository = new();
    private readonly Mock<IModuleRepository> _moduleRepository = new();
    private readonly Mock<ICurrentUserService> _currentUser = new();
    private readonly ModulesController _controller;
    private readonly Module _stored = new() { Id = 7, Name = "M", Code = "M", SystemPrompt = "Antigas", CourseId = 3, Position = 2 };

    public ModulesControllerPromptTests()
    {
        _controller = new ModulesController(_moduleService.Object, _courseRepository.Object, _moduleRepository.Object,
            Mock.Of<ISubscriptionRepository>(), Mock.Of<IAIModelService>(), _currentUser.Object,
            Mock.Of<ISqsMessagingService>(), Mock.Of<ILogger<ModulesController>>());

        _currentUser.Setup(c => c.GetCurrentUser()).Returns(new User
        {
            UserId = 1, Username = "u", Email = "u@x.com", FirstName = "U", LastName = "U", UserType = "manager", UniversityId = 1,
        });
        _moduleRepository.Setup(r => r.GetByIdAsync(7)).ReturnsAsync(_stored);
        _courseRepository.Setup(r => r.GetByIdAsync(3)).ReturnsAsync(new Course { Id = 3, Name = "C", Code = "C", UniversityId = 1 });
        _moduleService.Setup(s => s.GetByIdAsync(7)).ReturnsAsync(_stored);
        _moduleService.Setup(s => s.UpdateAsync(7, It.IsAny<Module>(), It.IsAny<User>()))
            .ReturnsAsync((int _, Module m, User _) => m);
        _moduleService.Setup(s => s.CreateAsync(It.IsAny<Module>(), It.IsAny<User>()))
            .ReturnsAsync((Module m, User _) => m);
    }

    private static bool IsValid(object dto)
        => Validator.TryValidateObject(dto, new ValidationContext(dto), new List<ValidationResult>(), validateAllProperties: true);

    [Fact]
    public void ModuleCreateRequest_EmptyOrMissingPrompt_PassesValidation()
    {
        Assert.True(IsValid(new ModuleCreateRequest { Name = "N", Code = "C", CourseId = 3, SystemPrompt = "" }));
        Assert.True(IsValid(new ModuleCreateRequest { Name = "N", Code = "C", CourseId = 3, SystemPrompt = null }));
        var fromJson = JsonSerializer.Deserialize<ModuleCreateRequest>("{\"name\":\"N\",\"code\":\"C\",\"courseId\":3}",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.True(IsValid(fromJson));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task CreateModule_EmptyOrMissingPrompt_CreatesWithEmptyPrompt(string? prompt)
    {
        var result = await _controller.CreateModule(new ModuleCreateRequest { Name = "N", Code = "C", CourseId = 3, SystemPrompt = prompt });

        Assert.IsType<CreatedAtActionResult>(result.Result);
        _moduleService.Verify(s => s.CreateAsync(It.Is<Module>(m => m.SystemPrompt == ""), It.IsAny<User>()), Times.Once);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task UpdateModule_BlankPrompt_ClearsIt(string prompt)
    {
        await _controller.UpdateModule(7, new ModuleUpdateRequest { SystemPrompt = prompt });

        _moduleService.Verify(s => s.UpdateAsync(7, It.Is<Module>(m => m.SystemPrompt == ""), It.IsAny<User>()), Times.Once);
    }

    [Fact]
    public async Task UpdateModule_PromptNotSent_KeepsStoredPrompt()
    {
        await _controller.UpdateModule(7, new ModuleUpdateRequest { Name = "Novo" });

        _moduleService.Verify(s => s.UpdateAsync(7, It.Is<Module>(m => m.SystemPrompt == "Antigas" && m.Name == "Novo"), It.IsAny<User>()), Times.Once);
    }

    [Fact]
    public async Task UpdateModule_PassesACopy_SoTheServiceSeesTheChange()
    {
        await _controller.UpdateModule(7, new ModuleUpdateRequest { SystemPrompt = "Novas" });

        Assert.Equal("Antigas", _stored.SystemPrompt);
        _moduleService.Verify(s => s.UpdateAsync(7, It.Is<Module>(m => !ReferenceEquals(m, _stored) && m.SystemPrompt == "Novas"), It.IsAny<User>()), Times.Once);
    }

    [Fact]
    public async Task GetModule_ExposesPosition()
    {
        _moduleService.Setup(s => s.GetWithDetailsAsync(7)).ReturnsAsync(new ModuleDetailViewModel { Module = _stored });

        var ok = Assert.IsType<OkObjectResult>((await _controller.GetModule(7)).Result);

        Assert.Equal(2, Assert.IsType<ModuleDetailDto>(ok.Value).Position);
    }
}

public class AssignmentUpdateRequestTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public void ModuleIdAbsent_NotSpecified()
    {
        var req = JsonSerializer.Deserialize<AssignmentUpdateRequest>("{\"title\":\"T\",\"dueDate\":\"2027-01-01T00:00:00Z\"}", Web)!;
        Assert.False(req.ModuleIdSpecified);
        Assert.Null(req.ModuleId);
    }

    [Fact]
    public void ModuleIdNull_SpecifiedAsClear()
    {
        var req = JsonSerializer.Deserialize<AssignmentUpdateRequest>("{\"title\":\"T\",\"dueDate\":\"2027-01-01T00:00:00Z\",\"moduleId\":null}", Web)!;
        Assert.True(req.ModuleIdSpecified);
        Assert.Null(req.ModuleId);
    }

    [Fact]
    public void ModuleIdNumber_Specified()
    {
        var req = JsonSerializer.Deserialize<AssignmentUpdateRequest>("{\"title\":\"T\",\"dueDate\":\"2027-01-01T00:00:00Z\",\"moduleId\":8}", Web)!;
        Assert.True(req.ModuleIdSpecified);
        Assert.Equal(8, req.ModuleId);
    }
}
