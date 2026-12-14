using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

public sealed record MfaStatus(bool Available, bool Enabled, DateTime? EnabledAt, int BackupCodesLeft);

public sealed record MfaSetup(string Secret, string OtpAuthUri);

/// <summary>
/// Staff TOTP MFA (RFC 6238, SHA1, 6 digits, 30 s, ±1 step) with ten one-time backup codes.
/// Secrets are encrypted with <c>Mfa:SecretEncryptionKey</c> (base64 of 32 bytes); without that key
/// MFA is "unavailable": setup is refused and users who have MFA cannot sign in (fail closed).
/// Failures throw <see cref="Exceptions.ApiErrorException"/> with a snake_case code.
/// </summary>
public interface IMfaService
{
    public const string KeyConfigName = "Mfa:SecretEncryptionKey";
    public const string Issuer = "Tutoria";
    public const int BackupCodeCount = 10;
    public const int ChallengeMinutes = 5;
    public const int MaxChallengeAttempts = 5;

    /// <summary>True when <c>Mfa:SecretEncryptionKey</c> is set to a valid 32-byte key.</summary>
    bool IsAvailable { get; }

    Task<bool> IsEnabledAsync(int userId);
    Task<MfaStatus> GetStatusAsync(int userId);

    /// <summary>Staff only. Creates (or replaces) a pending secret; MFA turns on at <see cref="EnableAsync"/>.</summary>
    Task<MfaSetup> SetupAsync(int userId);

    /// <summary>Checks a code of the pending secret, turns MFA on and returns the ten backup codes (shown once).</summary>
    Task<List<string>> EnableAsync(int userId, string code);

    /// <summary>Turns MFA off after a TOTP or backup code.</summary>
    Task DisableAsync(int userId, string code);

    /// <summary>Super admin removes another user's MFA (lost device). Audit-logged.</summary>
    Task ResetAsync(int targetUserId, User superAdmin);

    /// <summary>After a correct password: an opaque single-use token for <see cref="VerifyLoginAsync"/>.</summary>
    Task<string> CreateLoginChallengeAsync(int userId);

    /// <summary>Second login step (TOTP or backup code). Returns the user id the login is for.</summary>
    Task<int> VerifyLoginAsync(string mfaToken, string code);
}
