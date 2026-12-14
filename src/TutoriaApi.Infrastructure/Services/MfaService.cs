using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;

namespace TutoriaApi.Infrastructure.Services;

/// <inheritdoc cref="IMfaService"/>
public class MfaService : IMfaService
{
    private const string BackupAlphabet = "abcdefghjkmnpqrstuvwxyz23456789";
    private const int BackupCodeLength = 8;
    private const int BackupHashWorkFactor = 10;

    private readonly IMfaRepository _repository;
    private readonly IUserRepository _users;
    private readonly IAuditLogService _audit;
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _clock;
    private readonly ILogger<MfaService> _logger;

    public MfaService(IMfaRepository repository, IUserRepository users, IAuditLogService audit,
        IConfiguration configuration, TimeProvider clock, ILogger<MfaService> logger)
    {
        _repository = repository;
        _users = users;
        _audit = audit;
        _configuration = configuration;
        _clock = clock;
        _logger = logger;
    }

    // Read on every call: the deployed configuration is reloaded from SSM / Key Vault.
    private byte[]? Key => SecretBox.ParseKey(_configuration[IMfaService.KeyConfigName]);

    public bool IsAvailable => Key != null;

    private DateTimeOffset Now => _clock.GetUtcNow();

    private static string Aad(int userId) => $"mfa:{userId}";

    private static ApiErrorException InvalidCode() => new(400, "invalid_code", "Código inválido. Confira e tente de novo.");

    private static ApiErrorException InvalidChallenge() => new(401, "mfa_token_invalid",
        "A verificação expirou. Entre novamente com sua senha.");

    public Task<bool> IsEnabledAsync(int userId) => _repository.IsEnabledAsync(userId);

    public async Task<MfaStatus> GetStatusAsync(int userId)
    {
        var mfa = await _repository.GetAsync(userId);
        var enabled = mfa?.EnabledAt != null && mfa.SecretEncrypted != null;
        var left = enabled ? await _repository.CountUnusedBackupCodesAsync(userId) : 0;
        return new MfaStatus(IsAvailable, enabled, enabled ? mfa!.EnabledAt : null, left);
    }

    private async Task<User> StaffUserAsync(int userId)
    {
        var user = await _users.GetByIdAsync(userId)
            ?? throw new ApiErrorException(404, "user_not_found", "Usuário não encontrado.");
        if (user.UserType == UserTypes.Student)
            throw new ApiErrorException(403, "mfa_staff_only", "A verificação em duas etapas é só para a equipe.");
        return user;
    }

    public async Task<MfaSetup> SetupAsync(int userId)
    {
        var key = Key ?? throw ApiErrorException.MfaUnavailable();
        var user = await StaffUserAsync(userId);
        var mfa = await _repository.GetAsync(userId);
        if (mfa?.EnabledAt != null)
            throw new ApiErrorException(409, "mfa_already_enabled", "A verificação em duas etapas já está ativa.");

        var secret = Totp.NewSecret();
        var encrypted = SecretBox.Encrypt(key, secret, Aad(userId));
        if (mfa == null)
        {
            await _repository.AddAsync(new UserMfa
            {
                UserId = userId, PendingSecretEncrypted = encrypted, PendingCreatedAt = Now.UtcDateTime,
            });
        }
        else
        {
            mfa.PendingSecretEncrypted = encrypted;
            mfa.PendingCreatedAt = Now.UtcDateTime;
            await _repository.SaveChangesAsync();
        }

        var account = string.IsNullOrWhiteSpace(user.Email) ? user.Username : user.Email;
        return new MfaSetup(Base32.Encode(secret), Totp.OtpAuthUri(IMfaService.Issuer, account, secret));
    }

    public async Task<List<string>> EnableAsync(int userId, string code)
    {
        var key = Key ?? throw ApiErrorException.MfaUnavailable();
        var user = await StaffUserAsync(userId);
        var mfa = await _repository.GetAsync(userId);
        if (mfa?.EnabledAt != null)
            throw new ApiErrorException(409, "mfa_already_enabled", "A verificação em duas etapas já está ativa.");
        if (mfa?.PendingSecretEncrypted == null)
            throw new ApiErrorException(409, "mfa_setup_required", "Comece pela configuração do aplicativo autenticador.");

        var secret = Decrypt(key, mfa.PendingSecretEncrypted, userId);
        var step = Totp.Verify(secret, code, Now) ?? throw InvalidCode();

        mfa.SecretEncrypted = mfa.PendingSecretEncrypted;
        mfa.PendingSecretEncrypted = null;
        mfa.PendingCreatedAt = null;
        mfa.EnabledAt = Now.UtcDateTime;
        mfa.LastUsedStep = step;
        await _repository.SaveChangesAsync();

        var codes = Enumerable.Range(0, IMfaService.BackupCodeCount).Select(_ => NewBackupCode()).ToList();
        await _repository.ReplaceBackupCodesAsync(userId,
            codes.Select(c => BCrypt.Net.BCrypt.HashPassword(Normalize(c), BackupHashWorkFactor)).ToList());

        await _audit.LogAsync(user.UserId, user.Username, user.UniversityId, "MfaEnabled", "User", user.UserId,
            user.Username);
        return codes;
    }

    public async Task DisableAsync(int userId, string code)
    {
        var user = await StaffUserAsync(userId);
        var mfa = await _repository.GetAsync(userId);
        if (mfa?.EnabledAt == null || mfa.SecretEncrypted == null)
            throw new ApiErrorException(409, "mfa_not_enabled", "A verificação em duas etapas não está ativa.");

        var method = await CheckSecondFactorAsync(mfa, code) ?? throw InvalidCode();

        await _repository.DeleteAllAsync(userId);
        await _audit.LogAsync(user.UserId, user.Username, user.UniversityId, "MfaDisabled", "User", user.UserId,
            user.Username, new() { ["Method"] = (null, method) });
    }

    public async Task ResetAsync(int targetUserId, User superAdmin)
    {
        if (superAdmin.UserType != UserTypes.SuperAdmin)
            throw new UnauthorizedAccessException("Only super admins can reset MFA");
        var target = await _users.GetByIdAsync(targetUserId)
            ?? throw new ApiErrorException(404, "user_not_found", "Usuário não encontrado.");
        var had = await _repository.GetAsync(targetUserId) != null;

        await _repository.DeleteAllAsync(targetUserId);
        await _audit.LogAsync(superAdmin.UserId, superAdmin.Username, target.UniversityId, "MfaReset", "User",
            target.UserId, target.Username, new() { ["HadMfa"] = (had, false) });
    }

    public async Task<string> CreateLoginChallengeAsync(int userId)
    {
        if (!IsAvailable) throw ApiErrorException.MfaUnavailable();
        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        await _repository.AddChallengeAsync(new MfaLoginChallenge
        {
            UserId = userId,
            TokenHash = HashToken(token),
            ExpiresAt = Now.UtcDateTime.AddMinutes(IMfaService.ChallengeMinutes),
        });
        return token;
    }

    public async Task<int> VerifyLoginAsync(string mfaToken, string code)
    {
        if (string.IsNullOrWhiteSpace(mfaToken)) throw InvalidChallenge();
        var now = Now.UtcDateTime;
        var challenge = await _repository.GetChallengeByHashAsync(HashToken(mfaToken.Trim()));
        if (challenge == null || challenge.ConsumedAt != null || challenge.ExpiresAt <= now)
            throw InvalidChallenge();
        if (!IsAvailable) throw ApiErrorException.MfaUnavailable();

        // One attempt is taken before the code is checked, so parallel guesses cannot pass the cap.
        if (!await _repository.TryReserveAttemptAsync(challenge.Id, IMfaService.MaxChallengeAttempts, now))
            throw InvalidChallenge();

        var mfa = await _repository.GetAsync(challenge.UserId);
        var method = mfa?.EnabledAt != null && mfa.SecretEncrypted != null
            ? await CheckSecondFactorAsync(mfa, code)
            : null;
        if (method == null)
        {
            await _repository.ExpireIfExhaustedAsync(challenge.Id, IMfaService.MaxChallengeAttempts, now);
            throw InvalidCode();
        }

        if (!await _repository.TryConsumeChallengeAsync(challenge.Id, now))
            throw InvalidChallenge();

        if (method == "backup_code")
        {
            var user = await _users.GetByIdAsync(challenge.UserId);
            await _audit.LogAsync(challenge.UserId, user?.Username ?? "", user?.UniversityId, "MfaBackupCodeUsed", "User",
                challenge.UserId, user?.Username);
        }
        return challenge.UserId;
    }

    /// <summary>"totp" or "backup_code" when the code is right (and now spent), else null.</summary>
    private async Task<string?> CheckSecondFactorAsync(UserMfa mfa, string code)
    {
        var digits = new string((code ?? "").Where(char.IsAsciiDigit).ToArray());
        var looksLikeTotp = digits.Length == Totp.Digits && (code ?? "").Trim().Length <= Totp.Digits + 1;
        if (looksLikeTotp)
        {
            var key = Key ?? throw ApiErrorException.MfaUnavailable();
            var secret = Decrypt(key, mfa.SecretEncrypted!, mfa.UserId);
            var step = Totp.Verify(secret, code, Now, mfa.LastUsedStep);
            return step != null && await _repository.TryAdvanceStepAsync(mfa.UserId, step.Value) ? "totp" : null;
        }

        var normalized = Normalize(code);
        if (normalized.Length != BackupCodeLength) return null;
        foreach (var candidate in await _repository.GetUnusedBackupCodesAsync(mfa.UserId))
        {
            if (BCrypt.Net.BCrypt.Verify(normalized, candidate.CodeHash))
                return await _repository.TryUseBackupCodeAsync(candidate.Id, Now.UtcDateTime) ? "backup_code" : null;
        }
        return null;
    }

    private byte[] Decrypt(byte[] key, string blob, int userId)
    {
        try
        {
            return SecretBox.Decrypt(key, blob, Aad(userId));
        }
        catch (CryptographicException ex)
        {
            // The key changed (or the row was tampered with): fail closed, a super admin resets the user.
            _logger.LogError(ex, "MFA secret of user {UserId} could not be decrypted", userId);
            throw ApiErrorException.MfaUnavailable();
        }
    }

    private static string NewBackupCode()
    {
        var chars = new char[BackupCodeLength];
        for (var i = 0; i < chars.Length; i++)
            chars[i] = BackupAlphabet[RandomNumberGenerator.GetInt32(BackupAlphabet.Length)];
        return new string(chars, 0, 4) + "-" + new string(chars, 4, 4);
    }

    private static string Normalize(string? code)
        => new string((code ?? "").ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());

    public static string HashToken(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static string Base64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
