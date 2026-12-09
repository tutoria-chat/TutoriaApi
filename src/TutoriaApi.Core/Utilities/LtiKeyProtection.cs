using System.Security.Cryptography;
using System.Text;

namespace TutoriaApi.Core.Utilities;

/// <summary>
/// At-rest protection of the LTI tool's RSA private key (LtiToolKey.PrivateKeyPem): AES-256-GCM
/// with a key from configuration (Lti:KeyEncryptionKey, base64 of 32 bytes), the key id (Kid) as
/// associated data so a ciphertext can't be moved to another row. Stored as
/// "enc:v1:" + base64(nonce 12 | ciphertext | tag 16). Plain PEM rows (before the key was set)
/// are still read; the API encrypts them at startup once the key exists.
/// </summary>
public static class LtiKeyProtection
{
    public const string Prefix = "enc:v1:";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public static bool IsEncrypted(string? stored) => stored != null && stored.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The 32-byte key from its base64 config value, or null when missing or invalid.</summary>
    public static byte[]? ParseKey(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) return null;
        try
        {
            var key = Convert.FromBase64String(base64.Trim());
            return key.Length == 32 ? key : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static string Encrypt(string pem, byte[] key, string kid)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var plain = Encoding.UTF8.GetBytes(pem);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(key, TagSize))
        {
            aes.Encrypt(nonce, plain, cipher, tag, Encoding.UTF8.GetBytes(kid));
        }
        return Prefix + Convert.ToBase64String(nonce.Concat(cipher).Concat(tag).ToArray());
    }

    public static string Decrypt(string stored, byte[] key, string kid)
    {
        if (!IsEncrypted(stored)) throw new ArgumentException("Value is not encrypted.", nameof(stored));
        var blob = Convert.FromBase64String(stored[Prefix.Length..]);
        if (blob.Length < NonceSize + TagSize) throw new CryptographicException("Encrypted LTI key is truncated.");
        var nonce = blob[..NonceSize];
        var tag = blob[^TagSize..];
        var cipher = blob[NonceSize..^TagSize];
        var plain = new byte[cipher.Length];
        using (var aes = new AesGcm(key, TagSize))
        {
            aes.Decrypt(nonce, cipher, tag, plain, Encoding.UTF8.GetBytes(kid));
        }
        return Encoding.UTF8.GetString(plain);
    }
}
