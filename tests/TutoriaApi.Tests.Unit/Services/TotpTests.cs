using System.Security.Cryptography;
using System.Text;
using TutoriaApi.Core.Utilities;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

public class TotpTests
{
    // RFC 6238 Appendix B: seeds are the ASCII strings below, 8 digits, 30 s step.
    private static readonly byte[] Sha1Seed = Encoding.ASCII.GetBytes("12345678901234567890");
    private static readonly byte[] Sha256Seed = Encoding.ASCII.GetBytes("12345678901234567890123456789012");
    private static readonly byte[] Sha512Seed = Encoding.ASCII.GetBytes(
        "1234567890123456789012345678901234567890123456789012345678901234");

    [Theory]
    [InlineData(59L, "94287082", "46119246", "90693936")]
    [InlineData(1111111109L, "07081804", "68084774", "25091201")]
    [InlineData(1111111111L, "14050471", "67062674", "99943326")]
    [InlineData(1234567890L, "89005924", "91819424", "93441116")]
    [InlineData(2000000000L, "69279037", "90698825", "38618901")]
    [InlineData(20000000000L, "65353130", "77737706", "47863826")]
    public void Compute_Rfc6238Vectors(long unixTime, string sha1, string sha256, string sha512)
    {
        var step = Totp.TimeStep(DateTimeOffset.FromUnixTimeSeconds(unixTime));
        Assert.Equal(sha1, Totp.Compute(Sha1Seed, step, 8, "SHA1"));
        Assert.Equal(sha256, Totp.Compute(Sha256Seed, step, 8, "SHA256"));
        Assert.Equal(sha512, Totp.Compute(Sha512Seed, step, 8, "SHA512"));
    }

    [Fact]
    public void Compute_SixDigits_IsTheLastSixOfTheRfcValue()
    {
        var step = Totp.TimeStep(DateTimeOffset.FromUnixTimeSeconds(59));
        Assert.Equal("287082", Totp.Compute(Sha1Seed, step));
    }

    [Fact]
    public void Verify_AcceptsOneStepEitherSide()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1234567890);
        var step = Totp.TimeStep(now);
        foreach (var offset in new[] { -1, 0, 1 })
            Assert.Equal(step + offset, Totp.Verify(Sha1Seed, Totp.Compute(Sha1Seed, step + offset), now));
        Assert.Null(Totp.Verify(Sha1Seed, Totp.Compute(Sha1Seed, step + 2), now));
        Assert.Null(Totp.Verify(Sha1Seed, Totp.Compute(Sha1Seed, step - 2), now));
    }

    [Fact]
    public void Verify_UsedStepIsNotAcceptedAgain()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1234567890);
        var step = Totp.TimeStep(now);
        var code = Totp.Compute(Sha1Seed, step);
        Assert.Null(Totp.Verify(Sha1Seed, code, now, lastUsedStep: step));
        Assert.Equal(step, Totp.Verify(Sha1Seed, code, now, lastUsedStep: step - 1));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12a456")]
    public void Verify_MalformedCode_Null(string? code)
    {
        Assert.Null(Totp.Verify(Sha1Seed, code, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Verify_SpacesAreIgnored()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1234567890);
        var code = Totp.Compute(Sha1Seed, Totp.TimeStep(now));
        Assert.NotNull(Totp.Verify(Sha1Seed, code[..3] + " " + code[3..], now));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("f", "MY")]
    [InlineData("fo", "MZXQ")]
    [InlineData("foo", "MZXW6")]
    [InlineData("foob", "MZXW6YQ")]
    [InlineData("fooba", "MZXW6YTB")]
    [InlineData("foobar", "MZXW6YTBOI")]
    public void Base32_Rfc4648Vectors(string plain, string encoded)
    {
        Assert.Equal(encoded, Base32.Encode(Encoding.ASCII.GetBytes(plain)));
        Assert.Equal(plain, Encoding.ASCII.GetString(Base32.Decode(encoded)));
    }

    [Fact]
    public void Base32_RoundTripsRandomSecrets()
    {
        for (var i = 0; i < 50; i++)
        {
            var secret = RandomNumberGenerator.GetBytes(20);
            Assert.Equal(secret, Base32.Decode(Base32.Encode(secret)));
        }
    }

    [Fact]
    public void OtpAuthUri_HasIssuerLabelAndParameters()
    {
        var uri = Totp.OtpAuthUri("Tutoria", "ana@uni.br", Sha1Seed);
        Assert.Equal("otpauth://totp/Tutoria:ana%40uni.br?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&issuer=Tutoria&algorithm=SHA1&digits=6&period=30", uri);
    }
}

public class SecretBoxTests
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);

    [Fact]
    public void EncryptDecrypt_RoundTrip()
    {
        var blob = SecretBox.Encrypt(Key, new byte[] { 1, 2, 3 }, "mfa:7");
        Assert.StartsWith("v1:", blob);
        Assert.Equal(new byte[] { 1, 2, 3 }, SecretBox.Decrypt(Key, blob, "mfa:7"));
    }

    [Fact]
    public void Decrypt_OtherOwnerOrKey_Fails()
    {
        var blob = SecretBox.Encrypt(Key, new byte[] { 1, 2, 3 }, "mfa:7");
        Assert.ThrowsAny<CryptographicException>(() => SecretBox.Decrypt(Key, blob, "mfa:8"));
        Assert.ThrowsAny<CryptographicException>(() => SecretBox.Decrypt(RandomNumberGenerator.GetBytes(32), blob, "mfa:7"));
        Assert.ThrowsAny<CryptographicException>(() => SecretBox.Decrypt(Key, "plain", "mfa:7"));
    }

    [Fact]
    public void Encrypt_SameInput_DifferentBlobs()
    {
        Assert.NotEqual(SecretBox.Encrypt(Key, new byte[] { 1 }, "a"), SecretBox.Encrypt(Key, new byte[] { 1 }, "a"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("AAAA")]
    public void ParseKey_Invalid_Null(string? value)
    {
        Assert.Null(SecretBox.ParseKey(value));
    }

    [Fact]
    public void ParseKey_ThirtyTwoBytes()
    {
        Assert.Equal(Key, SecretBox.ParseKey(Convert.ToBase64String(Key)));
    }
}
