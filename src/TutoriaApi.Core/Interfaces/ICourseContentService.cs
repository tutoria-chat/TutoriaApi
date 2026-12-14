using TutoriaApi.Core.Entities;
using FileEntity = TutoriaApi.Core.Entities.File;

namespace TutoriaApi.Core.Interfaces;

/// <summary>One module in the course assistant view.</summary>
/// <param name="Instructions">The module's own instructions; null when it follows the course default.</param>
public sealed record CourseAssistantModuleView(
    int Id,
    string Name,
    int Position,
    string? Instructions,
    bool UsesCourseDefault,
    string TutorLanguage);

/// <summary>The course-wide assistant instructions and how each module of the outline uses them.</summary>
/// <param name="Instructions">Course-wide instructions; null = the built-in default.</param>
public sealed record CourseAssistantView(
    int CourseId,
    string? Instructions,
    List<CourseAssistantModuleView> Modules);

/// <summary>
/// The course page's "Conteúdo" outline: module order, course-wide assistant instructions and per-file
/// reprocessing. Access is always <see cref="ICourseAccessService"/>: KeyNotFoundException when the course
/// (or file) does not exist, UnauthorizedAccessException when the caller may not work on it, and
/// <see cref="TutoriaApi.Core.Exceptions.ApiErrorException"/> for rule refusals.
/// </summary>
public interface ICourseContentService
{
    /// <summary>
    /// Sets positions 0..n-1 in the given order. <paramref name="moduleIds"/> must be exactly the course's
    /// active modules, each once (else 400 <c>invalid_module_order</c>). Audit-logged (<c>ReorderModules</c>).
    /// </summary>
    Task ReorderModulesAsync(int courseId, IReadOnlyList<int>? moduleIds, User currentUser);

    Task<CourseAssistantView> GetAssistantAsync(int courseId, User currentUser);

    /// <summary>Null or blank clears the course default. Audit-logged (<c>UpdateAssistantInstructions</c>) when it changes.</summary>
    Task<CourseAssistantView> SetAssistantAsync(int courseId, string? instructions, User currentUser);

    /// <summary>
    /// Re-queues one module file: text extraction, or the transcription for a YouTube file. Its status goes back
    /// to pending; returns the file with module, course and institution loaded. 503 <c>reprocess_unavailable</c>
    /// (status restored) when the job queue refuses it.
    /// </summary>
    Task<FileEntity> ReprocessFileAsync(int fileId, User currentUser);
}
