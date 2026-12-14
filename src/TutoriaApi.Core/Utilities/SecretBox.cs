using System.Security.Cryptography;
using System.Text;

namespace TutoriaApi.Core.Utilities;

/// <summary>
/// AES-256-GCM for small secrets at rest. Blob = "v1:" + base64(nonce[12] | tag[16] | ciphertext);
/// the associated data binds a blob to its owner (a blob copied to another row does not decrypt).
/// </summary>
public static class SecretBox
{
    private const string Prefix = "v1:";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    /// <summary>The 32-byte key from base64, or null when missing or malformed (the feature is then unavailable).</summary>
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

    public static string Encrypt(byte[] key, byte[] plaintext, string associatedData)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plaintext.Length];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintext, cipher, tag, Encoding.UTF8.GetBytes(associatedData));

        var blob = new byte[NonceSize + TagSize + cipher.Length];
        nonce.CopyTo(blob, 0);
        tag.CopyTo(blob, NonceSize);
        cipher.CopyTo(blob, NonceSize + TagSize);
        return Prefix + Convert.ToBase64String(blob);
    }

    /// <summary>Throws <see cref="CryptographicException"/> on a wrong key, tampered blob or other owner.</summary>
    public static byte[] Decrypt(byte[] key, string blob, string associatedData)
    {
        if (!blob.StartsWith(Prefix, StringComparison.Ordinal))
            throw new CryptographicException("Unknown secret format");
        var raw = Convert.FromBase64String(blob[Prefix.Length..]);
        if (raw.Length < NonceSize + TagSize) throw new CryptographicException("Secret too short");

        var plaintext = new byte[raw.Length - NonceSize - TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(raw.AsSpan(0, NonceSize), raw.AsSpan(NonceSize + TagSize), raw.AsSpan(NonceSize, TagSize),
            plaintext, Encoding.UTF8.GetBytes(associatedData));
        return plaintext;
    }
}
