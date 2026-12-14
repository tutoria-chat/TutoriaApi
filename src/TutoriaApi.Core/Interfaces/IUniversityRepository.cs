using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

public interface IUniversityRepository : IRepository<University>
{
    Task<University?> GetByNameAsync(string name);

    /// <summary>Raw AllowedOrigins values across all institutions (for the CORS allowlist).</summary>
    Task<List<string>> GetAllAllowedOriginsAsync();
    Task<University?> GetByCodeAsync(string code);
    Task<University?> GetByIdWithCoursesAsync(int id);
    Task<List<University>> GetByIdsAsync(List<int> ids);
    Task<bool> ExistsByNameAsync(string name);
    Task<bool> ExistsByCodeAsync(string code);
    Task<(IEnumerable<University> Items, int Total)> SearchAsync(string? search, int page, int pageSize);
    Task<int> GetProfessorsCountAsync(int universityId);
    Task<int> GetModulesCountByCourseAsync(int courseId);
    Task<int> GetAssignedProfessorsCountByCourseAsync(int courseId);
    Task<int> GetStudentsCountByCourseAsync(int courseId);
    /// <summary>Direct SQL update for HasAssignments — bypasses EF Core change tracking.</summary>
    Task<int> SetHasAssignmentsAsync(int id, bool hasAssignments);

    /// <summary>Direct SQL update for HasAIQuizzes — bypasses EF Core change tracking.</summary>
    Task<int> SetHasAIQuizzesAsync(int id, bool hasAIQuizzes);
    Task<int> SetHasTutorChatAsync(int id, bool hasTutorChat, int dailyChatMessageLimit);
    Task<int> SetHasExamsAsync(int id, bool hasExams);
    Task<int> SetAllowProfessorCourseCreationAsync(int id, bool allow);

    /// <summary>Direct SQL update of the grading-mode fields (one statement, so the
    /// DB check constraint sees type and mode together).</summary>
    /// <summary>Stores a MEC institution's score-mode safeguards attestation (JSON + when/who).</summary>
    Task<int> SetScoreAttestationAsync(int id, string attestationJson, int attestedByUserId, DateTime attestedAt);
    Task<int> SetGradingModeAsync(int id, string institutionType, string gradingMode,
        string? contractRef, int changedByUserId, DateTime changedAt);
}
