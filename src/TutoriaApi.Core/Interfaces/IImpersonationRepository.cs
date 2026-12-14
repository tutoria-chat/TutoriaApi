using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

public interface IImpersonationRepository
{
    Task<ImpersonationSession> AddAsync(ImpersonationSession session);
    Task<ImpersonationSession?> GetAsync(int sessionId);

    /// <summary>True while the session was not ended and has not expired.</summary>
    Task<bool> IsActiveAsync(int sessionId, DateTime nowUtc);

    /// <summary>Ends the session; false when it was already ended.</summary>
    Task<bool> EndAsync(int sessionId, DateTime nowUtc);
}
