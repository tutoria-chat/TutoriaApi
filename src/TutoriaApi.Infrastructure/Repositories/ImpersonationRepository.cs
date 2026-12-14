using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Infrastructure.Repositories;

/// <inheritdoc cref="IImpersonationRepository"/>
public class ImpersonationRepository : IImpersonationRepository
{
    private readonly TutoriaDbContext _context;

    public ImpersonationRepository(TutoriaDbContext context)
    {
        _context = context;
    }

    public async Task<ImpersonationSession> AddAsync(ImpersonationSession session)
    {
        _context.ImpersonationSessions.Add(session);
        await _context.SaveChangesAsync();
        return session;
    }

    public Task<ImpersonationSession?> GetAsync(int sessionId)
        => _context.ImpersonationSessions.FirstOrDefaultAsync(s => s.Id == sessionId);

    public Task<bool> IsActiveAsync(int sessionId, DateTime nowUtc)
        => _context.ImpersonationSessions.AnyAsync(s => s.Id == sessionId && s.EndedAt == null && s.ExpiresAt > nowUtc);

    public async Task<bool> EndAsync(int sessionId, DateTime nowUtc)
    {
        var session = await _context.ImpersonationSessions.FirstOrDefaultAsync(s => s.Id == sessionId && s.EndedAt == null);
        if (session == null) return false;
        session.EndedAt = nowUtc;
        await _context.SaveChangesAsync();
        return true;
    }
}
