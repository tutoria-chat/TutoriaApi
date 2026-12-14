using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Moq;
using TutoriaApi.Infrastructure.Helpers;
using TutoriaApi.Infrastructure.Services;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

/// <summary>Optional RS256 signing + JWKS (off by default).</summary>
public class JwtSigningKeysTests
{
    private const string Secret = "unit-test-secret-key-that-is-long-enough-123456";
    private static readonly string Pem = RSA.Create(2048).ExportRSAPrivateKeyPem();

    private static IConfiguration Config(string? pem = null, string? kid = null) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = Secret,
            ["Jwt:Issuer"] = "TutoriaAuthApi",
            ["Jwt:Audience"] = "TutoriaApi",
            [JwtSigningKeys.RsaPemConfigName] = pem,
            [JwtSigningKeys.RsaKeyIdConfigName] = kid,
        }).Build();

    private static JwtService Service(IConfiguration config)
        => new(config, Mock.Of<ILogger<JwtService>>(), JwtSigningKeys.FromConfiguration(config));

    [Fact]
    public void NotConfigured_Hs256AndEmptyJwks()
    {
        var keys = JwtSigningKeys.FromConfiguration(Config());
        Assert.False(keys.RsaEnabled);
        Assert.Equal(SecurityAlgorithms.HmacSha256, keys.SigningCredentials.Algorithm);
        Assert.Equal("{\"keys\":[]}", JsonSerializer.Serialize(keys.Jwks()));

        var token = Service(Config()).GenerateToken("1", "manager", new[] { "api.read" });
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        Assert.Equal("HS256", jwt.Header.Alg);
        Assert.Null(jwt.Header.Kid);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void HalfConfigured_StaysOff(bool withPem, bool withKid)
    {
        var keys = JwtSigningKeys.FromConfiguration(Config(withPem ? Pem : null, withKid ? "k1" : null));
        Assert.False(keys.RsaEnabled);
    }

    [Fact]
    public void BadPemOrSmallKey_StaysOff()
    {
        Assert.False(JwtSigningKeys.FromConfiguration(Config("not a pem", "k1")).RsaEnabled);
        Assert.False(JwtSigningKeys.FromConfiguration(Config(RSA.Create(1024).ExportRSAPrivateKeyPem(), "k1")).RsaEnabled);
    }

    [Fact]
    public void Configured_Rs256WithKid_JwksPublishesThePublicKey()
    {
        var config = Config(Pem, "2026-12");
        var keys = JwtSigningKeys.FromConfiguration(config);
        Assert.True(keys.RsaEnabled);

        var token = Service(config).GenerateToken("1", "manager", new[] { "api.read" });
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        Assert.Equal("RS256", jwt.Header.Alg);
        Assert.Equal("2026-12", jwt.Header.Kid);

        using var jwks = JsonDocument.Parse(JsonSerializer.Serialize(keys.Jwks()));
        var key = Assert.Single(jwks.RootElement.GetProperty("keys").EnumerateArray());
        Assert.Equal("RSA", key.GetProperty("kty").GetString());
        Assert.Equal("RS256", key.GetProperty("alg").GetString());
        Assert.Equal("sig", key.GetProperty("use").GetString());
        Assert.Equal("2026-12", key.GetProperty("kid").GetString());
        Assert.False(key.TryGetProperty("d", out _)); // never the private part

        // Someone holding only the JWK verifies the token.
        var publicKey = new RsaSecurityKey(new RSAParameters
        {
            Modulus = Base64UrlEncoder.DecodeBytes(key.GetProperty("n").GetString()),
            Exponent = Base64UrlEncoder.DecodeBytes(key.GetProperty("e").GetString()),
        }) { KeyId = "2026-12" };
        new JwtSecurityTokenHandler().ValidateToken(token, new TokenValidationParameters
        {
            IssuerSigningKey = publicKey, ValidIssuer = "TutoriaAuthApi", ValidAudience = "TutoriaApi",
        }, out _);
    }

    [Fact]
    public void Configured_ValidatesBothRs256AndOldHs256Tokens()
    {
        var oldToken = Service(Config()).GenerateToken("1", "manager", new[] { "api.read" });
        var config = Config(Pem, "k1");
        var service = Service(config);
        var newToken = service.GenerateRefreshToken("1", "manager", new[] { "api.read" });

        Assert.NotNull(service.ValidateToken(oldToken));
        Assert.NotNull(service.ValidateToken(newToken));
    }

    [Fact]
    public void NotConfigured_RejectsAnRs256Token()
    {
        var rsToken = Service(Config(Pem, "k1")).GenerateToken("1", "manager", new[] { "api.read" });
        Assert.Null(Service(Config()).ValidateToken(rsToken));
    }

    [Fact]
    public void PemWithEscapedNewlines_IsAccepted()
    {
        Assert.True(JwtSigningKeys.FromConfiguration(Config(Pem.Replace("\n", "\\n"), "k1")).RsaEnabled);
    }
}
