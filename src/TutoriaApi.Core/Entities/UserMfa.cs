namespace TutoriaApi.Core.Entities;

/// <summary>
/// Staff TOTP second factor of one user. Secrets are AES-GCM encrypted with Mfa:SecretEncryptionKey
/// (Core/Utilities/SecretBox, the user id as associated data). A pending secret waits for the first
/// code (enable); <see cref="EnabledAt"/> set = MFA on.
/// </summary>
public class UserMfa : BaseEntity
{
    public int UserId { get; set; }
    public string? SecretEncrypted { get; set; }
    public string? PendingSecretEncrypted { get; set; }
    public DateTime? PendingCreatedAt { get; set; }
    public DateTime? EnabledAt { get; set; }
    /// <summary>Last TOTP time step accepted: a code is never accepted twice.</summary>
    public long? LastUsedStep { get; set; }
}

/// <summary>One-time recovery code (BCrypt hash); <see cref="UsedAt"/> set = spent.</summary>
public class UserMfaBackupCode : BaseEntity
{
    public int UserId { get; set; }
    public required string CodeHash { get; set; }
    public DateTime? UsedAt { get; set; }
}

/// <summary>
/// Second step of a password login for a user with MFA: the opaque token handed to the client is
/// stored only as a SHA-256 hash. Five minutes, single use, five wrong codes at most.
/// </summary>
public class MfaLoginChallenge : BaseEntity
{
    public int UserId { get; set; }
    public required string TokenHash { get; set; }
    public DateTime ExpiresAt { get; set; }
    public int FailedAttempts { get; set; }
    public DateTime? ConsumedAt { get; set; }
}
