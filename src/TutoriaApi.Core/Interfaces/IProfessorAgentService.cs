using TutoriaApi.Core.DTOs;
using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

public interface IProfessorAgentService
{
    Task<ProfessorAgent?> GetByIdAsync(int id);
    Task<ProfessorAgent?> GetByProfessorIdAsync(int professorId);
    Task<IEnumerable<ProfessorAgent>> GetAllAgentsAsync(int? universityId = null);
    Task<IEnumerable<ProfessorAgentStatusDto>> GetProfessorAgentStatusAsync(int? universityId = null);
    /// <summary><paramref name="requiredUniversityId"/>: the professor must belong to it (callers that are not super admins).</summary>
    Task<ProfessorAgent> CreateAgentAsync(int professorId, string name, string? description, string? systemPrompt, string? tutorLanguage, int? aiModelId, int? requiredUniversityId = null);
    Task<ProfessorAgent> UpdateAgentAsync(int id, int currentUserId, string currentUserType, int? currentUserUniversityId, string? name, string? description, string? systemPrompt, string? tutorLanguage, int? aiModelId, bool? isActive);
    Task DeactivateAgentAsync(int id, int currentUserId, string currentUserType, int? currentUserUniversityId);
    Task ActivateAgentAsync(int id, int currentUserId, string currentUserType, int? currentUserUniversityId);
    Task DeleteAgentAsync(int id, int currentUserId, string currentUserType, int? currentUserUniversityId);
    Task<ProfessorAgentToken> CreateTokenAsync(int agentId, int currentUserId, string currentUserType, string name, string? description, bool allowChat, DateTime? expiresAt);
    Task<IEnumerable<ProfessorAgentToken>> GetTokensByAgentIdAsync(int agentId);
}
