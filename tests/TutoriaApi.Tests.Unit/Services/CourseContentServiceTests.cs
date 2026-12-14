using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Services;
using Xunit;
using FileEntity = TutoriaApi.Core.Entities.File;

namespace TutoriaApi.Tests.Unit.Services;

public class CourseContentServiceTests
{
    private readonly Mock<ICourseAccessService> _access = new();
    private readonly Mock<ICourseRepository> _courses = new();
    private readonly Mock<IModuleRepository> _modules = new();
    private readonly Mock<IFileRepository> _files = new();
    private readonly Mock<ISqsMessagingService> _sqs = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly CourseContentService _service;

    private static readonly User Professor = new()
    {
        UserId = 2, Username = "prof", Email = "p@t.com", FirstName = "P", LastName = "R",
        UserType = "professor", UniversityId = 10,
    };

    private readonly Course _course = new() { Id = 5, Name = "Cálculo", Code = "C1", UniversityId = 10 };

    public CourseContentServiceTests()
    {
        _service = new CourseContentService(_access.Object, _courses.Object, _modules.Object, _files.Object,
            _sqs.Object, _audit.Object, Mock.Of<ILogger<CourseContentService>>());
        _access.Setup(a => a.GetAccessibleCourseAsync(5, Professor)).ReturnsAsync(_course);
    }

    private static Module Mod(int id, int position, string prompt = "") => new()
    {
        Id = id, CourseId = 5, Name = $"Módulo {id}", Code = $"M{id}", SystemPrompt = prompt, Position = position,
    };

    private void Outline(params Module[] modules)
        => _modules.Setup(r => r.GetOutlineByCourseIdAsync(5)).ReturnsAsync(modules.ToList());

    private void VerifyNoAudit()
        => _audit.Verify(a => a.LogAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string?>(),
            It.IsAny<Dictionary<string, (object?, object?)>?>()), Times.Never);

    // ── Module order ───────────────────────────────────────────────────────────

    [Fact]
    public async Task ReorderModulesAsync_ExactSet_SetsPositionsAndAudits()
    {
        Outline(Mod(1, 0), Mod(2, 1), Mod(3, 2));
        IReadOnlyDictionary<int, int>? saved = null;
        _modules.Setup(r => r.SetPositionsAsync(It.IsAny<IReadOnlyDictionary<int, int>>()))
            .Callback<IReadOnlyDictionary<int, int>>(p => saved = p)
            .Returns(Task.CompletedTask);

        await _service.ReorderModulesAsync(5, [3, 1, 2], Professor);

        Assert.NotNull(saved);
        Assert.Equal(0, saved![3]);
        Assert.Equal(1, saved[1]);
        Assert.Equal(2, saved[2]);
        _audit.Verify(a => a.LogAsync(2, "prof", 10, "ReorderModules", "Course", 5, "Cálculo",
            It.Is<Dictionary<string, (object? OldValue, object? NewValue)>>(c =>
                (string)c["ModuleOrder"].OldValue! == "1,2,3" && (string)c["ModuleOrder"].NewValue! == "3,1,2")),
            Times.Once);
    }

    [Theory]
    [InlineData(new[] { 1, 2 })]          // missing one
    [InlineData(new[] { 1, 2, 3, 4 })]    // extra (another course or deleted)
    [InlineData(new[] { 1, 1, 2 })]       // duplicate
    [InlineData(new[] { 1, 2, 9 })]       // foreign id
    [InlineData(new int[0])]
    public async Task ReorderModulesAsync_NotExactlyTheModules_Returns400Code(int[] ids)
    {
        Outline(Mod(1, 0), Mod(2, 1), Mod(3, 2));

        var ex = await Assert.ThrowsAsync<ApiErrorException>(() => _service.ReorderModulesAsync(5, ids, Professor));

        Assert.Equal(400, ex.Status);
        Assert.Equal("invalid_module_order", ex.Code);
        _modules.Verify(r => r.SetPositionsAsync(It.IsAny<IReadOnlyDictionary<int, int>>()), Times.Never);
    }

    [Fact]
    public async Task ReorderModulesAsync_NullList_Returns400Code()
    {
        Outline(Mod(1, 0));

        var ex = await Assert.ThrowsAsync<ApiErrorException>(() => _service.ReorderModulesAsync(5, null, Professor));
        Assert.Equal("invalid_module_order", ex.Code);
    }

    [Fact]
    public async Task ReorderModulesAsync_EmptyCourseEmptyList_IsANoOp()
    {
        Outline();

        await _service.ReorderModulesAsync(5, [], Professor);

        _modules.Verify(r => r.SetPositionsAsync(It.IsAny<IReadOnlyDictionary<int, int>>()), Times.Never);
        VerifyNoAudit();
    }

    [Fact]
    public async Task ReorderModulesAsync_SameOrder_SavesNothing()
    {
        Outline(Mod(1, 0), Mod(2, 1));

        await _service.ReorderModulesAsync(5, [1, 2], Professor);

        _modules.Verify(r => r.SetPositionsAsync(It.IsAny<IReadOnlyDictionary<int, int>>()), Times.Never);
        VerifyNoAudit();
    }

    [Fact]
    public async Task ReorderModulesAsync_NoAccess_RefusedBeforeLookingAtTheBody()
    {
        _access.Setup(a => a.GetAccessibleCourseAsync(5, Professor)).ThrowsAsync(new UnauthorizedAccessException());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.ReorderModulesAsync(5, null, Professor));
        _modules.Verify(r => r.GetOutlineByCourseIdAsync(It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task ReorderModulesAsync_UnknownCourse_ThrowsKeyNotFound()
    {
        _access.Setup(a => a.GetAccessibleCourseAsync(5, Professor)).ThrowsAsync(new KeyNotFoundException());

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ReorderModulesAsync(5, [1], Professor));
    }

    // ── Course-wide assistant ─────────────────────────────────────────────────

    [Fact]
    public async Task GetAssistantAsync_ListsModulesWithTheirSource()
    {
        _course.AssistantInstructions = "Seja paciente.";
        Outline(Mod(1, 0, "Foque em derivadas."), Mod(2, 1, "  "));

        var view = await _service.GetAssistantAsync(5, Professor);

        Assert.Equal(5, view.CourseId);
        Assert.Equal("Seja paciente.", view.Instructions);
        Assert.Equal(2, view.Modules.Count);
        Assert.Equal("Foque em derivadas.", view.Modules[0].Instructions);
        Assert.False(view.Modules[0].UsesCourseDefault);
        Assert.Null(view.Modules[1].Instructions);
        Assert.True(view.Modules[1].UsesCourseDefault);
        Assert.Equal(1, view.Modules[1].Position);
        Assert.Equal("pt-br", view.Modules[1].TutorLanguage);
    }

    [Fact]
    public async Task GetAssistantAsync_NoAccess_Throws()
    {
        _access.Setup(a => a.GetAccessibleCourseAsync(5, Professor)).ThrowsAsync(new UnauthorizedAccessException());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.GetAssistantAsync(5, Professor));
    }

    [Fact]
    public async Task SetAssistantAsync_NewText_TrimsSavesAndAudits()
    {
        Outline();

        var view = await _service.SetAssistantAsync(5, "  Seja paciente.  ", Professor);

        Assert.Equal("Seja paciente.", view.Instructions);
        Assert.Equal("Seja paciente.", _course.AssistantInstructions);
        _courses.Verify(r => r.UpdateAsync(_course), Times.Once);
        _audit.Verify(a => a.LogAsync(2, "prof", 10, "UpdateAssistantInstructions", "Course", 5, "Cálculo",
            It.Is<Dictionary<string, (object? OldValue, object? NewValue)>>(c =>
                c["AssistantInstructions"].OldValue == null && (string)c["AssistantInstructions"].NewValue! == "Seja paciente.")),
            Times.Once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SetAssistantAsync_NullOrBlank_Clears(string? input)
    {
        _course.AssistantInstructions = "Antigo";
        Outline();

        var view = await _service.SetAssistantAsync(5, input, Professor);

        Assert.Null(view.Instructions);
        Assert.Null(_course.AssistantInstructions);
        _courses.Verify(r => r.UpdateAsync(_course), Times.Once);
    }

    [Fact]
    public async Task SetAssistantAsync_SameText_NoSaveNoAudit()
    {
        _course.AssistantInstructions = "Igual";
        Outline();

        await _service.SetAssistantAsync(5, "Igual", Professor);

        _courses.Verify(r => r.UpdateAsync(It.IsAny<Course>()), Times.Never);
        VerifyNoAudit();
    }

    [Fact]
    public async Task SetAssistantAsync_TooLong_Returns400Code()
    {
        var ex = await Assert.ThrowsAsync<ApiErrorException>(() =>
            _service.SetAssistantAsync(5, new string('a', CourseContentService.MaxInstructionsLength + 1), Professor));

        Assert.Equal("instructions_too_long", ex.Code);
        _courses.Verify(r => r.UpdateAsync(It.IsAny<Course>()), Times.Never);
    }

    [Fact]
    public async Task SetAssistantAsync_NoAccess_SavesNothing()
    {
        _access.Setup(a => a.GetAccessibleCourseAsync(5, Professor)).ThrowsAsync(new UnauthorizedAccessException());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.SetAssistantAsync(5, "x", Professor));
        _courses.Verify(r => r.UpdateAsync(It.IsAny<Course>()), Times.Never);
    }

    // ── Per-file reprocessing ─────────────────────────────────────────────────

    private FileEntity FileOf(string? sourceType = null, string processing = "ready")
    {
        var module = Mod(3, 0);
        module.Course = _course;
        return new FileEntity
        {
            Id = 70, Name = "aula.pdf", FileType = "pdf", ModuleId = 3, Module = module, IsActive = true,
            ProcessingStatus = processing, SourceType = sourceType,
            SourceUrl = sourceType == "youtube" ? "https://youtu.be/x" : null,
            TranscriptionStatus = sourceType == "youtube" ? "failed" : null, TranscriptLanguage = "es",
        };
    }

    [Fact]
    public async Task ReprocessFileAsync_Document_ResetsToPendingAndQueuesExtraction()
    {
        var file = FileOf();
        _files.Setup(r => r.GetWithModuleAsync(70)).ReturnsAsync(file);
        string? statusWhenQueued = null;
        _sqs.Setup(s => s.SendExtractionJobAsync(70, 3)).ReturnsAsync(true)
            .Callback(() => statusWhenQueued = file.ProcessingStatus);

        var result = await _service.ReprocessFileAsync(70, Professor);

        Assert.Equal("pending", result.ProcessingStatus);
        Assert.Equal("pending", statusWhenQueued);
        _files.Verify(r => r.UpdateAsync(file), Times.Once);
        _access.Verify(a => a.EnsureAccessAsync(_course, Professor), Times.Once);
        _sqs.Verify(s => s.SendTranscriptionJobAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ReprocessFileAsync_Youtube_QueuesTranscription()
    {
        var file = FileOf("youtube");
        _files.Setup(r => r.GetWithModuleAsync(70)).ReturnsAsync(file);
        _sqs.Setup(s => s.SendTranscriptionJobAsync(70, "https://youtu.be/x", "es")).ReturnsAsync(true);

        var result = await _service.ReprocessFileAsync(70, Professor);

        Assert.Equal("pending", result.TranscriptionStatus);
        Assert.Equal("pending", result.ProcessingStatus);
        _sqs.Verify(s => s.SendTranscriptionJobAsync(70, "https://youtu.be/x", "es"), Times.Once);
        _sqs.Verify(s => s.SendExtractionJobAsync(It.IsAny<int>(), It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task ReprocessFileAsync_QueueRefuses_RestoresStatusAnd503()
    {
        var file = FileOf(processing: "failed");
        _files.Setup(r => r.GetWithModuleAsync(70)).ReturnsAsync(file);
        _sqs.Setup(s => s.SendExtractionJobAsync(70, 3)).ReturnsAsync(false);

        var ex = await Assert.ThrowsAsync<ApiErrorException>(() => _service.ReprocessFileAsync(70, Professor));

        Assert.Equal(503, ex.Status);
        Assert.Equal("reprocess_unavailable", ex.Code);
        Assert.Equal("failed", file.ProcessingStatus);
    }

    [Fact]
    public async Task ReprocessFileAsync_NoAccess_ChangesNothing()
    {
        var file = FileOf();
        _files.Setup(r => r.GetWithModuleAsync(70)).ReturnsAsync(file);
        _access.Setup(a => a.EnsureAccessAsync(_course, Professor)).ThrowsAsync(new UnauthorizedAccessException());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.ReprocessFileAsync(70, Professor));

        Assert.Equal("ready", file.ProcessingStatus);
        _files.Verify(r => r.UpdateAsync(It.IsAny<FileEntity>()), Times.Never);
        _sqs.Verify(s => s.SendExtractionJobAsync(It.IsAny<int>(), It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task ReprocessFileAsync_UnknownFile_ThrowsKeyNotFound()
    {
        _files.Setup(r => r.GetWithModuleAsync(70)).ReturnsAsync((FileEntity?)null);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ReprocessFileAsync(70, Professor));
    }

    [Fact]
    public async Task ReprocessFileAsync_InactiveFile_ThrowsKeyNotFound()
    {
        var file = FileOf();
        file.IsActive = false;
        _files.Setup(r => r.GetWithModuleAsync(70)).ReturnsAsync(file);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ReprocessFileAsync(70, Professor));
    }

    [Fact]
    public async Task ReprocessFileAsync_AgentFileWithoutModule_ThrowsKeyNotFound()
    {
        var file = new FileEntity { Id = 70, Name = "a", FileType = "pdf", ProfessorAgentId = 4, IsActive = true };
        _files.Setup(r => r.GetWithModuleAsync(70)).ReturnsAsync(file);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ReprocessFileAsync(70, Professor));
    }

    [Fact]
    public async Task ReprocessFileAsync_RemovedCourse_ThrowsKeyNotFound()
    {
        var file = FileOf();
        _course.DeletedAt = DateTime.UtcNow;
        _files.Setup(r => r.GetWithModuleAsync(70)).ReturnsAsync(file);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ReprocessFileAsync(70, Professor));
    }
}
