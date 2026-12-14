using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

public interface IModuleRepository : IRepository<Module>
{
    Task<Module?> GetWithDetailsAsync(int id);
    Task<IEnumerable<Module>> GetByCourseIdAsync(int courseId);
    Task<IEnumerable<Module>> GetByUniversityIdAsync(int universityId);
    Task<(IEnumerable<Module> Items, int Total)> SearchAsync(
        int? courseId,
        int? semester,
        int? year,
        string? search,
        int page,
        int pageSize,
        int? universityId = null,
        List<int>? allowedCourseIds = null);
    Task<bool> ExistsByCodeAndCourseAsync(string code, int courseId);
    Task<Dictionary<int, int>> GetFileCountsAsync(IEnumerable<int> moduleIds);
    Task<Dictionary<int, int>> GetTokenCountsAsync(IEnumerable<int> moduleIds);

    /// <summary>Active modules of a course in outline order: position, then name, then id.</summary>
    Task<List<Module>> GetOutlineByCourseIdAsync(int courseId);

    /// <summary>Highest position among the course's active modules; null when it has none.</summary>
    Task<int?> GetMaxPositionAsync(int courseId);

    /// <summary>Saves new positions (module id → position) in one round trip.</summary>
    Task SetPositionsAsync(IReadOnlyDictionary<int, int> positionsByModuleId);

    /// <summary>Un-places every assignment placed in this module (the module was deleted).</summary>
    Task<int> ClearAssignmentPlacementsAsync(int moduleId);
}
