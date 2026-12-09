using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

/// <summary>At-rest protection of the LTI tool private key (see Core.Utilities.LtiKeyProtection).</summary>
public interface ILtiKeyProtectionService
{
    /// <summary>True when Lti:KeyEncryptionKey is configured (valid base64 of 32 bytes).</summary>
    bool IsConfigured { get; }

    /// <summary>What to store for a new key: encrypted when configured, else the PEM (with a warning).</summary>
    string Protect(string privateKeyPem, string kid);

    /// <summary>The PEM of a stored key. Throws when it is encrypted and the encryption key is missing.</summary>
    string Unprotect(LtiToolKey key);

    /// <summary>Startup: encrypts every plain-text row once the encryption key is configured. Returns how many.</summary>
    Task<int> EncryptExistingAsync();
}
