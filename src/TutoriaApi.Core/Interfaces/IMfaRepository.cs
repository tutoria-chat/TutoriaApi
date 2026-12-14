using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

/// <summary>Data access for staff MFA: the per-user row, backup codes and login challenges.</summary>
public interface IMfaRepository
{
    Task<UserMfa?> GetAsync(int userId);
    Task<bool> IsEnabledAsync(int userId);
    Task AddAsync(UserMfa mfa);
    Task SaveChangesAsync();

    /// <summary>Removes the user's MFA row, backup codes and open login challenges.</summary>
    Task DeleteAllAsync(int userId);

    Task<List<UserMfaBackupCode>> GetUnusedBackupCodesAsync(int userId);
    Task<int> CountUnusedBackupCodesAsync(int userId);

    /// <summary>Drops every backup code of the user and stores the new hashes.</summary>
    Task ReplaceBackupCodesAsync(int userId, IEnumerable<string> codeHashes);

    /// <summary>Atomically spends one code; false when it was already used (a concurrent request won).</summary>
    Task<bool> TryUseBackupCodeAsync(int backupCodeId, DateTime nowUtc);

    /// <summary>Atomically records a TOTP step; false when an equal or later step was already used.</summary>
    Task<bool> TryAdvanceStepAsync(int userId, long step);

    Task AddChallengeAsync(MfaLoginChallenge challenge);
    Task<MfaLoginChallenge?> GetChallengeByHashAsync(string tokenHash);

    /// <summary>Atomically marks the challenge used; false when it was already used or is out of attempts.</summary>
    Task<bool> TryConsumeChallengeAsync(int challengeId, DateTime nowUtc);

    /// <summary>
    /// Atomically takes one attempt of a live challenge (not used, not expired, fewer than
    /// <paramref name="maxAttempts"/> taken); false when none is left. Parallel guesses cannot exceed the cap.
    /// </summary>
    Task<bool> TryReserveAttemptAsync(int challengeId, int maxAttempts, DateTime nowUtc);

    /// <summary>After a wrong code: spends the challenge once its attempts reached the cap.</summary>
    Task ExpireIfExhaustedAsync(int challengeId, int maxAttempts, DateTime nowUtc);
}
