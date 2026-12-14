using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.Controllers;
using TutoriaApi.Web.API.DTOs;
using Xunit;
using FileEntity = TutoriaApi.Core.Entities.File;

namespace TutoriaApi.Tests.Unit.Controllers;

public class CourseContentControllerTests
{
    private readonly Mock<ICourseContentService> _service = new();
    private readonly Mock<ICurrentUserService> _user = new();
    private readonly CourseContentController _controller;

    private static readonly User Professor = new()
    {
        UserId = 2, Username = "p", Email = "p@t.com", FirstName = "P", LastName = "R", UserType = "professor", UniversityId = 1,
    };

    public CourseContentControllerTests()
    {
        _user.Setup(u => u.GetCurrentUser()).Returns(Professor);
        _controller = new CourseContentController(_service.Object, _user.Object, Mock.Of<ILogger<CourseContentController>>());
    }

    private static int? Status(IActionResult result) => result switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => null,
    };

    private static string? Code(IActionResult result)
        => (result as ObjectResult)?.Value?.GetType().GetProperty("code")?.GetValue(((ObjectResult)result).Value) as string;

    [Fact]
    public async Task ReorderModules_Ok_Returns204()
    {
        var result = await _controller.ReorderModules(5, new ModuleOrderRequest { ModuleIds = [2, 1] });

        Assert.IsType<NoContentResult>(result);
        _service.Verify(s => s.ReorderModulesAsync(5, It.Is<IReadOnlyList<int>>(l => l.SequenceEqual(new[] { 2, 1 })), Professor), Times.Once);
    }

    [Fact]
    public async Task ReorderModules_InvalidOrder_Returns400WithCode()
    {
        _service.Setup(s => s.ReorderModulesAsync(5, It.IsAny<IReadOnlyList<int>?>(), Professor))
            .ThrowsAsync(new ApiErrorException(400, "invalid_module_order", "x"));

        var result = await _controller.ReorderModules(5, new ModuleOrderRequest { ModuleIds = [1] });

        Assert.Equal(400, Status(result));
        Assert.Equal("invalid_module_order", Code(result));
    }

    [Fact]
    public async Task ReorderModules_MissingBody_PassesNullToService()
    {
        await _controller.ReorderModules(5, null);
        _service.Verify(s => s.ReorderModulesAsync(5, null, Professor), Times.Once);
    }

    [Fact]
    public async Task ReorderModules_NotFound_Returns404()
    {
        _service.Setup(s => s.ReorderModulesAsync(5, It.IsAny<IReadOnlyList<int>?>(), Professor)).ThrowsAsync(new KeyNotFoundException());
        var result = await _controller.ReorderModules(5, new ModuleOrderRequest());
        Assert.Equal(404, Status(result));
        Assert.Equal("course_not_found", Code(result));
    }

    [Fact]
    public async Task ReorderModules_Forbidden_Returns403()
    {
        _service.Setup(s => s.ReorderModulesAsync(5, It.IsAny<IReadOnlyList<int>?>(), Professor)).ThrowsAsync(new UnauthorizedAccessException());
        var result = await _controller.ReorderModules(5, new ModuleOrderRequest());
        Assert.Equal(403, Status(result));
        Assert.Equal("forbidden", Code(result));
    }

    [Fact]
    public async Task ReorderModules_Unexpected_Returns500()
    {
        _service.Setup(s => s.ReorderModulesAsync(5, It.IsAny<IReadOnlyList<int>?>(), Professor)).ThrowsAsync(new Exception("db"));
        Assert.Equal(500, Status(await _controller.ReorderModules(5, new ModuleOrderRequest())));
    }

    private static CourseAssistantView View() => new(5, "Curso", [
        new CourseAssistantModuleView(1, "Módulo 1", 0, null, true, "pt-br"),
        new CourseAssistantModuleView(2, "Módulo 2", 1, "Próprio", false, "en"),
    ]);

    [Fact]
    public async Task GetAssistant_MapsPayload()
    {
        _service.Setup(s => s.GetAssistantAsync(5, Professor)).ReturnsAsync(View());

        var ok = Assert.IsType<OkObjectResult>((await _controller.GetAssistant(5)).Result);
        var dto = Assert.IsType<CourseAssistantDto>(ok.Value);

        Assert.Equal(5, dto.CourseId);
        Assert.Equal("Curso", dto.Instructions);
        Assert.True(dto.Modules[0].UsesCourseDefault);
        Assert.Null(dto.Modules[0].Instructions);
        Assert.Equal("Próprio", dto.Modules[1].Instructions);
        Assert.Equal(1, dto.Modules[1].Position);
        Assert.Equal("en", dto.Modules[1].TutorLanguage);
    }

    [Fact]
    public async Task GetAssistant_Forbidden_Returns403()
    {
        _service.Setup(s => s.GetAssistantAsync(5, Professor)).ThrowsAsync(new UnauthorizedAccessException());
        Assert.Equal(403, Status((await _controller.GetAssistant(5)).Result!));
    }

    [Fact]
    public async Task SetAssistant_ReturnsSamePayloadAsGet()
    {
        _service.Setup(s => s.SetAssistantAsync(5, "Curso", Professor)).ReturnsAsync(View());

        var ok = Assert.IsType<OkObjectResult>((await _controller.SetAssistant(5, new CourseAssistantRequest { Instructions = "Curso" })).Result);

        Assert.Equal(2, Assert.IsType<CourseAssistantDto>(ok.Value).Modules.Count);
    }

    [Fact]
    public async Task SetAssistant_TooLong_Returns400WithCode()
    {
        _service.Setup(s => s.SetAssistantAsync(5, It.IsAny<string?>(), Professor))
            .ThrowsAsync(new ApiErrorException(400, "instructions_too_long", "x"));

        var result = (await _controller.SetAssistant(5, new CourseAssistantRequest { Instructions = "x" })).Result!;

        Assert.Equal(400, Status(result));
        Assert.Equal("instructions_too_long", Code(result));
    }

    [Fact]
    public async Task SetAssistant_NotFound_Returns404()
    {
        _service.Setup(s => s.SetAssistantAsync(5, null, Professor)).ThrowsAsync(new KeyNotFoundException());
        Assert.Equal(404, Status((await _controller.SetAssistant(5, null)).Result!));
    }
}

public class FilesControllerReprocessTests
{
    private readonly Mock<ICourseContentService> _content = new();
    private readonly Mock<ICurrentUserService> _user = new();
    private readonly FilesController _controller;

    private static readonly User Professor = new()
    {
        UserId = 2, Username = "p", Email = "p@t.com", FirstName = "P", LastName = "R", UserType = "professor", UniversityId = 1,
    };

    public FilesControllerReprocessTests()
    {
        _user.Setup(u => u.GetCurrentUser()).Returns(Professor);
        _controller = new FilesController(Mock.Of<IFileService>(), _user.Object, Mock.Of<ISqsMessagingService>(),
            _content.Object, Mock.Of<ILogger<FilesController>>());
    }

    private static int? Status(IActionResult result) => (result as ObjectResult)?.StatusCode;

    [Fact]
    public async Task ReprocessFile_Ok_ReturnsUpdatedFileDto()
    {
        var course = new Course { Id = 5, Name = "Cálculo", Code = "C", UniversityId = 1, University = new University { Id = 1, Name = "U", Code = "U" } };
        var module = new Module { Id = 3, Name = "Módulo 1", Code = "M", SystemPrompt = "", CourseId = 5, Course = course };
        _content.Setup(c => c.ReprocessFileAsync(70, Professor)).ReturnsAsync(new FileEntity
        {
            Id = 70, Name = "aula.pdf", FileType = "pdf", ModuleId = 3, Module = module, IsActive = true, ProcessingStatus = "pending",
        });

        var ok = Assert.IsType<OkObjectResult>((await _controller.ReprocessFile(70)).Result);
        var dto = Assert.IsType<FileDetailDto>(ok.Value);

        Assert.Equal("pending", dto.ProcessingStatus);
        Assert.Equal(5, dto.CourseId);
        Assert.Equal("Módulo 1", dto.ModuleName);
    }

    [Fact]
    public async Task ReprocessFile_NotFound_Returns404()
    {
        _content.Setup(c => c.ReprocessFileAsync(70, Professor)).ThrowsAsync(new KeyNotFoundException());
        Assert.Equal(404, Status((await _controller.ReprocessFile(70)).Result!));
    }

    [Fact]
    public async Task ReprocessFile_Forbidden_Returns403()
    {
        _content.Setup(c => c.ReprocessFileAsync(70, Professor)).ThrowsAsync(new UnauthorizedAccessException());
        Assert.Equal(403, Status((await _controller.ReprocessFile(70)).Result!));
    }

    [Fact]
    public async Task ReprocessFile_QueueDown_Returns503()
    {
        _content.Setup(c => c.ReprocessFileAsync(70, Professor))
            .ThrowsAsync(new ApiErrorException(503, "reprocess_unavailable", "x"));
        Assert.Equal(503, Status((await _controller.ReprocessFile(70)).Result!));
    }

    [Fact]
    public async Task ReprocessFile_Unexpected_Returns500()
    {
        _content.Setup(c => c.ReprocessFileAsync(70, Professor)).ThrowsAsync(new Exception("db"));
        Assert.Equal(500, Status((await _controller.ReprocessFile(70)).Result!));
    }
}
