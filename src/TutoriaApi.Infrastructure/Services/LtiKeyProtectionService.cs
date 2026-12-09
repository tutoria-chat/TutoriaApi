using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;

namespace TutoriaApi.Infrastructure.Services;

/// <summary>
/// The LTI tool private key signs launches' Deep Linking responses and the AGS token requests
/// that write grades into LMS gradebooks, so it is encrypted at rest with Lti:KeyEncryptionKey
/// (SSM /tutoria/{env}/Lti/KeyEncryptionKey or Key Vault Lti--KeyEncryptionKey; set by hand).
/// Without that value LTI keeps working on the plain key and logs a warning.
/// </summary>
public class LtiKeyProtectionService : ILtiKeyProtectionService
{
    public const string ConfigKey = "Lti:KeyEncryptionKey";

    private readonly ILtiToolKeyRepository _keys;
    private readonly ILogger<LtiKeyProtectionService> _logger;
    private readonly byte[]? _key;

    public LtiKeyProtectionService(ILtiToolKeyRepository keys, IConfiguration config, ILogger<LtiKeyProtectionService> logger)
    {
        _keys = keys;
        _logger = logger;
        var raw = config[ConfigKey];
        _key = LtiKeyProtection.ParseKey(raw);
        if (_key == null && !string.IsNullOrWhiteSpace(raw))
            _logger.LogError("{Config} is set but is not base64 of 32 bytes: ignored", ConfigKey);
    }

    public bool IsConfigured => _key != null;

    public string Protect(string privateKeyPem, string kid)
    {
        if (_key != null) return LtiKeyProtection.Encrypt(privateKeyPem, _key, kid);
        _logger.LogWarning("{Config} not configured: LTI tool key {Kid} stored without encryption", ConfigKey, kid);
        return privateKeyPem;
    }

    public string Unprotect(LtiToolKey key)
    {
        if (!LtiKeyProtection.IsEncrypted(key.PrivateKeyPem)) return key.PrivateKeyPem;
        if (_key == null)
            throw new InvalidOperationException(
                $"The LTI tool key is encrypted but {ConfigKey} is not configured: LTI signing is unavailable.");
        return LtiKeyProtection.Decrypt(key.PrivateKeyPem, _key, key.Kid);
    }

    public async Task<int> EncryptExistingAsync()
    {
        var all = (await _keys.GetAllAsync()).ToList();
        var plain = all.Where(k => !LtiKeyProtection.IsEncrypted(k.PrivateKeyPem)).ToList();
        if (plain.Count == 0) return 0;
        if (_key == null)
        {
            _logger.LogWarning("{Count} LTI tool key(s) stored without encryption: set {Config} to protect them",
                plain.Count, ConfigKey);
            return 0;
        }
        foreach (var k in plain)
        {
            k.PrivateKeyPem = LtiKeyProtection.Encrypt(k.PrivateKeyPem, _key, k.Kid);
            k.UpdatedAt = DateTime.UtcNow;
            await _keys.UpdateAsync(k);
        }
        _logger.LogInformation("Encrypted {Count} LTI tool key(s) at rest", plain.Count);
        return plain.Count;
    }
}
