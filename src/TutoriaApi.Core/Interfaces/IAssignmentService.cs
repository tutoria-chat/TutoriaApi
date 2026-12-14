using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

public record ContextFileUpload(Stream Stream, string FileName, string ContentType, long Size);

public class AssignmentWithDownloadUrl
{
    public Assignment Assignment { get; set; } = null!;
    public string? DownloadUrl { get; set; }
    public string? RubricDownloadUrl { get; set; }
    public List<(AssignmentContextFile File, string DownloadUrl)> ContextFiles { get; set; } = [];
}

public interface IAssignmentService
{
    /// <param name="moduleId">Only tasks placed in this module; null = every task of the course.</param>
    Task<(List<Assignment> Items, int Total)> GetPagedAsync(int courseId, int page, int pageSize, User currentUser, int? moduleId = null);
    Task<List<Assignment>> GetPublishedByCourseAsync(int courseId, User currentUser, int? moduleId = null);
    Task<AssignmentWithDownloadUrl?> GetByIdAsync(int id, User currentUser);
    Task<Assignment> CreateAsync(int courseId, string title, string? description, DateTime dueDate,
        string? keywords, string? gradingCriteria,
        Stream fileStream, string originalFileName, string contentType, long fileSize,
        Stream? rubricStream, string? rubricFileName, string? rubricContentType, long? rubricSize,
        User currentUser,
        List<ContextFileUpload>? contextFiles = null,
        int? moduleId = null);

    /// <summary>
    /// Updates the task. The module placement changes only when <paramref name="setModule"/> is true
    /// (the request carried <c>moduleId</c>): then <paramref name="moduleId"/> null clears it. A module of
    /// another course → <see cref="TutoriaApi.Core.Exceptions.ApiErrorException"/> 400 <c>module_not_in_course</c>.
    /// </summary>
    Task<Assignment> UpdateAsync(int id, string title, string? description, DateTime dueDate,
        string? keywords, string? gradingCriteria, User currentUser,
        bool setModule = false, int? moduleId = null);
    Task DeleteAsync(int id, User currentUser);
    Task<Assignment> TogglePublishAsync(int id, User currentUser);
}
