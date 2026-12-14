using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

public interface IAssignmentRepository : IRepository<Assignment>
{
    /// <param name="moduleId">Only tasks placed in this module; null = every task of the course.</param>
    Task<(List<Assignment> Items, int Total)> GetPagedByCourseIdAsync(int courseId, int page, int pageSize, bool includeUnpublished = true, int? moduleId = null);
    Task<Assignment?> GetByIdWithCourseAsync(int id);
    Task<List<Assignment>> GetPublishedByCourseIdAsync(int courseId, int? moduleId = null);
    Task AddContextFilesAsync(IEnumerable<AssignmentContextFile> contextFiles);
}
