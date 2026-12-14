using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Infrastructure.Repositories;

/// <inheritdoc cref="IMfaRepository"/>
public class MfaRepository : IMfaRepository
{
    private readonly TutoriaDbContext _context;

    public MfaRepository(TutoriaDbContext context)
    {
        _context = context;
    }

    public Task<UserMfa?> GetAsync(int userId)
        => _context.UserMfas.FirstOrDefaultAsync(m => m.UserId == userId);

    public Task<bool> IsEnabledAsync(int userId)
        => _context.UserMfas.AnyAsync(m => m.UserId == userId && m.EnabledAt != null && m.SecretEncrypted != null);

    public async Task AddAsync(UserMfa mfa)
    {
        _context.UserMfas.Add(mfa);
        await _context.SaveChangesAsync();
    }

    public Task SaveChangesAsync() => _context.SaveChangesAsync();

    public async Task DeleteAllAsync(int userId)
    {
        _context.MfaLoginChallenges.RemoveRange(await _context.MfaLoginChallenges.Where(c => c.UserId == userId).ToListAsync());
        _context.UserMfaBackupCodes.RemoveRange(await _context.UserMfaBackupCodes.Where(c => c.UserId == userId).ToListAsync());
        _context.UserMfas.RemoveRange(await _context.UserMfas.Where(m => m.UserId == userId).ToListAsync());
        await _context.SaveChangesAsync();
    }

    public Task<List<UserMfaBackupCode>> GetUnusedBackupCodesAsync(int userId)
        => _context.UserMfaBackupCodes.Where(c => c.UserId == userId && c.UsedAt == null).ToListAsync();

    public Task<int> CountUnusedBackupCodesAsync(int userId)
        => _context.UserMfaBackupCodes.CountAsync(c => c.UserId == userId && c.UsedAt == null);

    public async Task ReplaceBackupCodesAsync(int userId, IEnumerable<string> codeHashes)
    {
        _context.UserMfaBackupCodes.RemoveRange(await _context.UserMfaBackupCodes.Where(c => c.UserId == userId).ToListAsync());
        _context.UserMfaBackupCodes.AddRange(codeHashes.Select(h => new UserMfaBackupCode { UserId = userId, CodeHash = h }));
        await _context.SaveChangesAsync();
    }

    public async Task<bool> TryUseBackupCodeAsync(int backupCodeId, DateTime nowUtc)
    {
        if (!_context.Database.IsRelational())
        {
            var code = await _context.UserMfaBackupCodes.FirstOrDefaultAsync(c => c.Id == backupCodeId && c.UsedAt == null);
            if (code == null) return false;
            code.UsedAt = nowUtc;
            await _context.SaveChangesAsync();
            return true;
        }
        return await _context.UserMfaBackupCodes
            .Where(c => c.Id == backupCodeId && c.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UsedAt, nowUtc)) == 1;
    }

    public async Task<bool> TryAdvanceStepAsync(int userId, long step)
    {
        if (!_context.Database.IsRelational())
        {
            var mfa = await _context.UserMfas.FirstOrDefaultAsync(m => m.UserId == userId
                && (m.LastUsedStep == null || m.LastUsedStep < step));
            if (mfa == null) return false;
            mfa.LastUsedStep = step;
            await _context.SaveChangesAsync();
            return true;
        }
        return await _context.UserMfas
            .Where(m => m.UserId == userId && (m.LastUsedStep == null || m.LastUsedStep < step))
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastUsedStep, step)) == 1;
    }

    public async Task AddChallengeAsync(MfaLoginChallenge challenge)
    {
        // Housekeeping: the user's finished or expired challenges go when a new one starts.
        var cutoff = DateTime.UtcNow;
        _context.MfaLoginChallenges.RemoveRange(await _context.MfaLoginChallenges
            .Where(c => c.UserId == challenge.UserId && (c.ExpiresAt < cutoff || c.ConsumedAt != null))
            .ToListAsync());
        _context.MfaLoginChallenges.Add(challenge);
        await _context.SaveChangesAsync();
    }

    public Task<MfaLoginChallenge?> GetChallengeByHashAsync(string tokenHash)
        => _context.MfaLoginChallenges.AsNoTracking().FirstOrDefaultAsync(c => c.TokenHash == tokenHash);

    public async Task<bool> TryConsumeChallengeAsync(int challengeId, DateTime nowUtc)
    {
        if (!_context.Database.IsRelational())
        {
            var c = await _context.MfaLoginChallenges.FirstOrDefaultAsync(x => x.Id == challengeId && x.ConsumedAt == null);
            if (c == null) return false;
            c.ConsumedAt = nowUtc;
            await _context.SaveChangesAsync();
            return true;
        }
        return await _context.MfaLoginChallenges
            .Where(c => c.Id == challengeId && c.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ConsumedAt, nowUtc)) == 1;
    }

    public async Task<bool> TryReserveAttemptAsync(int challengeId, int maxAttempts, DateTime nowUtc)
    {
        if (!_context.Database.IsRelational())
        {
            var c = await _context.MfaLoginChallenges.FirstOrDefaultAsync(x => x.Id == challengeId
                && x.ConsumedAt == null && x.ExpiresAt > nowUtc && x.FailedAttempts < maxAttempts);
            if (c == null) return false;
            c.FailedAttempts++;
            await _context.SaveChangesAsync();
            return true;
        }
        return await _context.MfaLoginChallenges
            .Where(c => c.Id == challengeId && c.ConsumedAt == null && c.ExpiresAt > nowUtc && c.FailedAttempts < maxAttempts)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.FailedAttempts, c => c.FailedAttempts + 1)) == 1;
    }

    public async Task ExpireIfExhaustedAsync(int challengeId, int maxAttempts, DateTime nowUtc)
    {
        if (!_context.Database.IsRelational())
        {
            var c = await _context.MfaLoginChallenges.FirstOrDefaultAsync(x => x.Id == challengeId
                && x.ConsumedAt == null && x.FailedAttempts >= maxAttempts);
            if (c == null) return;
            c.ConsumedAt = nowUtc;
            await _context.SaveChangesAsync();
            return;
        }
        await _context.MfaLoginChallenges
            .Where(c => c.Id == challengeId && c.ConsumedAt == null && c.FailedAttempts >= maxAttempts)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ConsumedAt, nowUtc));
    }
}
