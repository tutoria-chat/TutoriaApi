using Microsoft.Extensions.Logging;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;
using FileEntity = TutoriaApi.Core.Entities.File;

namespace TutoriaApi.Infrastructure.Services;

/// <inheritdoc cref="ICourseContentService"/>
public class CourseContentService : ICourseContentService
{
    private const string YoutubeSource = "youtube";
    private const string Pending = "pending";

    /// <summary>Course-wide instructions go into every chat prompt of the course: keep them bounded.</summary>
    public const int MaxInstructionsLength = 20000;

    private readonly ICourseAccessService _courseAccess;
    private readonly ICourseRepository _courseRepository;
    private readonly IModuleRepository _moduleRepository;
    private readonly IFileRepository _fileRepository;
    private readonly ISqsMessagingService _sqs;
    private readonly IAuditLogService _audit;
    private readonly ILogger<CourseContentService> _logger;

    public CourseContentService(
        ICourseAccessService courseAccess,
        ICourseRepository courseRepository,
        IModuleRepository moduleRepository,
        IFileRepository fileRepository,
        ISqsMessagingService sqs,
        IAuditLogService audit,
        ILogger<CourseContentService> logger)
    {
        _courseAccess = courseAccess;
        _courseRepository = courseRepository;
        _moduleRepository = moduleRepository;
        _fileRepository = fileRepository;
        _sqs = sqs;
        _audit = audit;
        _logger = logger;
    }

    public async Task ReorderModulesAsync(int courseId, IReadOnlyList<int>? moduleIds, User currentUser)
    {
        // Access first: an id out of reach answers 403/404 whatever the body says.
        var course = await _courseAccess.GetAccessibleCourseAsync(courseId, currentUser);
        var outline = await _moduleRepository.GetOutlineByCourseIdAsync(courseId);

        var current = outline.Select(m => m.Id).ToList();
        if (moduleIds == null
            || moduleIds.Count != current.Count
            || moduleIds.Distinct().Count() != moduleIds.Count
            || !moduleIds.ToHashSet().SetEquals(current))
        {
            throw new ApiErrorException(400, "invalid_module_order",
                "A nova ordem precisa conter cada módulo desta disciplina exatamente uma vez.");
        }

        var positions = moduleIds.Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        var unchanged = outline.All(m => m.Position == positions[m.Id]);
        if (unchanged) return;

        await _moduleRepository.SetPositionsAsync(positions);

        await _audit.LogAsync(
            userId: currentUser.UserId,
            username: currentUser.Username,
            universityId: course.UniversityId,
            action: "ReorderModules",
            entityType: "Course",
            entityId: course.Id,
            entityName: course.Name,
            changes: new Dictionary<string, (object? OldValue, object? NewValue)>
            {
                ["ModuleOrder"] = (string.Join(",", current), string.Join(",", moduleIds)),
            });
    }

    public async Task<CourseAssistantView> GetAssistantAsync(int courseId, User currentUser)
    {
        var course = await _courseAccess.GetAccessibleCourseAsync(courseId, currentUser);
        return await BuildViewAsync(course);
    }

    public async Task<CourseAssistantView> SetAssistantAsync(int courseId, string? instructions, User currentUser)
    {
        var course = await _courseAccess.GetAccessibleCourseAsync(courseId, currentUser);

        var next = AssistantInstructionsRule.Normalize(instructions);
        if (next is { Length: > MaxInstructionsLength })
            throw new ApiErrorException(400, "instructions_too_long",
                $"As instruções podem ter no máximo {MaxInstructionsLength} caracteres.");

        var previous = course.AssistantInstructions;
        if (!string.Equals(previous, next, StringComparison.Ordinal))
        {
            course.AssistantInstructions = next;
            course.UpdatedAt = DateTime.UtcNow;
            await _courseRepository.UpdateAsync(course);

            await _audit.LogAsync(
                userId: currentUser.UserId,
                username: currentUser.Username,
                universityId: course.UniversityId,
                action: "UpdateAssistantInstructions",
                entityType: "Course",
                entityId: course.Id,
                entityName: course.Name,
                changes: new Dictionary<string, (object? OldValue, object? NewValue)>
                {
                    ["AssistantInstructions"] = (previous, next),
                });
        }

        return await BuildViewAsync(course);
    }

    public async Task<FileEntity> ReprocessFileAsync(int fileId, User currentUser)
    {
        var file = await _fileRepository.GetWithModuleAsync(fileId);
        // Only module material: agent files and removed files/modules are not part of a course outline.
        if (file == null || !file.IsActive || file.ModuleId == null || file.Module is not { IsActive: true })
            throw new KeyNotFoundException($"File {fileId} not found");

        var course = file.Module.Course
            ?? await _courseRepository.GetWithDetailsAsync(file.Module.CourseId)
            ?? throw new KeyNotFoundException($"File {fileId} not found");
        if (course.DeletedAt != null)
            throw new KeyNotFoundException($"File {fileId} not found");
        await _courseAccess.EnsureAccessAsync(course, currentUser);

        var isYoutube = string.Equals(file.SourceType, YoutubeSource, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(file.SourceUrl);

        var previousProcessing = file.ProcessingStatus;
        var previousTranscription = file.TranscriptionStatus;

        // Status first, then the job: the worker must never see the old "ready" (it skips ready files)
        // nor have its result overwritten by this reset.
        file.ProcessingStatus = Pending;
        if (isYoutube) file.TranscriptionStatus = Pending;
        file.UpdatedAt = DateTime.UtcNow;
        await _fileRepository.UpdateAsync(file);

        var queued = isYoutube
            ? await _sqs.SendTranscriptionJobAsync(file.Id, file.SourceUrl!, file.TranscriptLanguage ?? "pt-br")
            : await _sqs.SendExtractionJobAsync(file.Id, file.ModuleId.Value);

        if (!queued)
        {
            file.ProcessingStatus = previousProcessing;
            file.TranscriptionStatus = previousTranscription;
            await _fileRepository.UpdateAsync(file);
            throw new ApiErrorException(503, "reprocess_unavailable",
                "Não foi possível reprocessar o arquivo agora. Tente novamente em alguns minutos.");
        }

        _logger.LogInformation("User {UserId} re-queued {Kind} for file {FileId}",
            currentUser.UserId, isYoutube ? "transcription" : "extraction", file.Id);

        await _audit.LogAsync(
            userId: currentUser.UserId,
            username: currentUser.Username,
            universityId: course.UniversityId,
            action: "ReprocessFile",
            entityType: "File",
            entityId: file.Id,
            entityName: file.Name,
            changes: null);

        return file;
    }

    private async Task<CourseAssistantView> BuildViewAsync(Course course)
    {
        var outline = await _moduleRepository.GetOutlineByCourseIdAsync(course.Id);
        var modules = outline
            .Select(m => new CourseAssistantModuleView(
                m.Id,
                m.Name,
                m.Position,
                AssistantInstructionsRule.UsesCourseDefault(m.SystemPrompt) ? null : m.SystemPrompt,
                AssistantInstructionsRule.UsesCourseDefault(m.SystemPrompt),
                m.TutorLanguage))
            .ToList();
        return new CourseAssistantView(course.Id, AssistantInstructionsRule.Normalize(course.AssistantInstructions), modules);
    }
}
