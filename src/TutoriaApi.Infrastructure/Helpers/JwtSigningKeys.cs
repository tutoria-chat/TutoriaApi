using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace TutoriaApi.Infrastructure.Helpers;

/// <summary>
/// Keys that sign and validate the API's JWTs. Default (nothing new configured): HS256 with
/// <c>Jwt:SecretKey</c>, exactly as before. With <c>Jwt:RsaPrivateKeyPem</c> (PKCS#1 or PKCS#8 PEM,
/// RSA ≥ 2048 bits) and <c>Jwt:RsaKeyId</c> both set: new tokens are RS256 with that kid, validation
/// accepts RS256 and HS256 (transition), and the public key is published at /.well-known/jwks.json.
/// A half or malformed RSA configuration leaves RS256 off (logged); it never signs with another key.
/// Read once at startup, so the bearer validation and the token issuer always agree; rotating needs a restart.
/// </summary>
public sealed class JwtSigningKeys
{
    public const string RsaPemConfigName = "Jwt:RsaPrivateKeyPem";
    public const string RsaKeyIdConfigName = "Jwt:RsaKeyId";

    public SymmetricSecurityKey Hmac { get; }
    public RsaSecurityKey? Rsa { get; }
    public bool RsaEnabled => Rsa != null;

    private JwtSigningKeys(SymmetricSecurityKey hmac, RsaSecurityKey? rsa)
    {
        Hmac = hmac;
        Rsa = rsa;
    }

    public static JwtSigningKeys FromConfiguration(IConfiguration configuration, ILogger? logger = null)
    {
        var secret = configuration["Jwt:SecretKey"] ?? throw new InvalidOperationException("JWT SecretKey not configured");
        var hmac = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));

        var pem = configuration[RsaPemConfigName];
        var kid = configuration[RsaKeyIdConfigName];
        if (string.IsNullOrWhiteSpace(pem) && string.IsNullOrWhiteSpace(kid))
            return new JwtSigningKeys(hmac, null);

        if (string.IsNullOrWhiteSpace(pem) || string.IsNullOrWhiteSpace(kid))
        {
            logger?.LogError("RS256 signing is off: {Pem} and {Kid} must both be set", RsaPemConfigName, RsaKeyIdConfigName);
            return new JwtSigningKeys(hmac, null);
        }

        try
        {
            var rsa = RSA.Create();
            rsa.ImportFromPem(pem.Replace("\\n", "\n"));
            if (rsa.KeySize < 2048)
            {
                logger?.LogError("RS256 signing is off: the RSA key has {Bits} bits (at least 2048 required)", rsa.KeySize);
                return new JwtSigningKeys(hmac, null);
            }
            // The private part must be there: this key signs.
            rsa.ExportParameters(includePrivateParameters: true);
            return new JwtSigningKeys(hmac, new RsaSecurityKey(rsa) { KeyId = kid.Trim() });
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            logger?.LogError("RS256 signing is off: {Pem} is not a valid RSA private key ({Error})", RsaPemConfigName, ex.Message);
            return new JwtSigningKeys(hmac, null);
        }
    }

    /// <summary>RS256 with the kid when configured, else HS256 (the existing behaviour).</summary>
    public SigningCredentials SigningCredentials => Rsa != null
        ? new SigningCredentials(Rsa, SecurityAlgorithms.RsaSha256)
        : new SigningCredentials(Hmac, SecurityAlgorithms.HmacSha256);

    /// <summary>Every key a token of ours may be signed with.</summary>
    public IReadOnlyList<SecurityKey> ValidationKeys => Rsa != null ? new SecurityKey[] { Hmac, Rsa } : new SecurityKey[] { Hmac };

    /// <summary>The JWK Set: the RSA public key, or no keys when RS256 is off.</summary>
    public object Jwks()
    {
        if (Rsa == null) return new { keys = Array.Empty<object>() };
        var p = Rsa.Rsa.ExportParameters(includePrivateParameters: false);
        return new
        {
            keys = new object[]
            {
                new
                {
                    kty = "RSA",
                    use = "sig",
                    alg = "RS256",
                    kid = Rsa.KeyId,
                    n = Base64UrlEncoder.Encode(p.Modulus),
                    e = Base64UrlEncoder.Encode(p.Exponent),
                },
            },
        };
    }
}
