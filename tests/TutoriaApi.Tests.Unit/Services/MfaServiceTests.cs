using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;
using TutoriaApi.Infrastructure.Data;
using TutoriaApi.Infrastructure.Repositories;
using TutoriaApi.Infrastructure.Services;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

/// <summary>Staff TOTP MFA with the real repository on the in-memory provider.</summary>
public class MfaServiceTests : IDisposable
{
    private readonly TutoriaDbContext _db;
    private readonly MfaRepository _repo;
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly Clock _clock = new(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
    private readonly Dictionary<string, string?> _settings = new()
    {
        [IMfaService.KeyConfigName] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
    };

    private static readonly User Professor = new()
    {
        UserId = 7, Username = "ana", Email = "ana@uni.br", FirstName = "Ana", LastName = "P", UserType = "professor", UniversityId = 3,
    };

    private static readonly User Root = new()
    {
        UserId = 1, Username = "root", Email = "root@t.com", FirstName = "R", LastName = "A", UserType = "super_admin",
    };

    public MfaServiceTests()
    {
        _db = new TutoriaDbContext(new DbContextOptionsBuilder<TutoriaDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _repo = new MfaRepository(_db);
        _users.Setup(u => u.GetByIdAsync(7)).ReturnsAsync(Professor);
    }

    public void Dispose() => _db.Dispose();

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private MfaService Service() => new(_repo, _users.Object, _audit.Object,
        new ConfigurationBuilder().AddInMemoryCollection(_settings).Build(), _clock, Mock.Of<ILogger<MfaService>>());

    private string CodeFor(string base32Secret, int stepOffset = 0)
        => Totp.Compute(Base32.Decode(base32Secret), Totp.TimeStep(_clock.Now) + stepOffset);

    private async Task<(string Secret, List<string> BackupCodes)> EnableAsync()
    {
        var service = Service();
        var setup = await service.SetupAsync(7);
        var codes = await service.EnableAsync(7, CodeFor(setup.Secret));
        return (setup.Secret, codes);
    }

    private static async Task<ApiErrorException> Fails(Func<Task> action) => await Assert.ThrowsAsync<ApiErrorException>(action);

    [Fact]
    public async Task Status_NoKey_Unavailable()
    {
        _settings[IMfaService.KeyConfigName] = null;
        var status = await Service().GetStatusAsync(7);
        Assert.False(status.Available);
        Assert.False(status.Enabled);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("short")]
    public async Task Setup_NoOrBadKey_Unavailable(string? key)
    {
        _settings[IMfaService.KeyConfigName] = key;
        var ex = await Fails(() => Service().SetupAsync(7));
        Assert.Equal(503, ex.Status);
        Assert.Equal("mfa_unavailable", ex.Code);
    }

    [Fact]
    public async Task Setup_Student_Refused()
    {
        _users.Setup(u => u.GetByIdAsync(9)).ReturnsAsync(new User
        {
            UserId = 9, Username = "s", Email = "s@t.com", FirstName = "S", LastName = "T", UserType = "student",
        });
        Assert.Equal("mfa_staff_only", (await Fails(() => Service().SetupAsync(9))).Code);
    }

    [Fact]
    public async Task Setup_ReturnsSecretAndUri_StoresOnlyCiphertext()
    {
        var setup = await Service().SetupAsync(7);

        Assert.Equal(32, setup.Secret.Length); // 20 bytes in base32
        Assert.StartsWith("otpauth://totp/Tutoria:ana%40uni.br?secret=" + setup.Secret, setup.OtpAuthUri);
        var row = await _db.UserMfas.SingleAsync();
        Assert.StartsWith("v1:", row.PendingSecretEncrypted);
        Assert.DoesNotContain(setup.Secret, row.PendingSecretEncrypted);
        Assert.Null(row.EnabledAt);
        Assert.False((await Service().GetStatusAsync(7)).Enabled);
    }

    [Fact]
    public async Task Enable_WithoutSetup_Conflict()
    {
        Assert.Equal("mfa_setup_required", (await Fails(() => Service().EnableAsync(7, "123456"))).Code);
    }

    [Fact]
    public async Task Enable_WrongCode_InvalidCode()
    {
        await Service().SetupAsync(7);
        var ex = await Fails(() => Service().EnableAsync(7, "000000"));
        Assert.Equal(400, ex.Status);
        Assert.Equal("invalid_code", ex.Code);
    }

    [Fact]
    public async Task Enable_RightCode_TenBackupCodesAndAudit()
    {
        var (_, codes) = await EnableAsync();

        Assert.Equal(10, codes.Count);
        Assert.Equal(10, codes.Distinct().Count());
        Assert.All(codes, c => Assert.Matches("^[a-z2-9]{4}-[a-z2-9]{4}$", c));
        Assert.All(await _db.UserMfaBackupCodes.ToListAsync(), b => Assert.StartsWith("$2", b.CodeHash));
        var status = await Service().GetStatusAsync(7);
        Assert.True(status.Enabled);
        Assert.Equal(10, status.BackupCodesLeft);
        Assert.NotNull(status.EnabledAt);
        _audit.Verify(a => a.LogAsync(7, "ana", 3, "MfaEnabled", "User", 7, "ana", null), Times.Once);
    }

    [Fact]
    public async Task Setup_WhenEnabled_Conflict()
    {
        await EnableAsync();
        Assert.Equal("mfa_already_enabled", (await Fails(() => Service().SetupAsync(7))).Code);
    }

    [Fact]
    public async Task Login_RightCode_ReturnsUser_TokenSingleUse()
    {
        var (secret, _) = await EnableAsync();
        var service = Service();
        var token = await service.CreateLoginChallengeAsync(7);
        _clock.Now = _clock.Now.AddSeconds(30); // next step: the enable code was already used

        Assert.Equal(7, await service.VerifyLoginAsync(token, CodeFor(secret)));
        Assert.Equal("mfa_token_invalid", (await Fails(() => service.VerifyLoginAsync(token, CodeFor(secret, 1)))).Code);
        Assert.DoesNotContain(token, (await _db.MfaLoginChallenges.SingleAsync()).TokenHash);
    }

    [Fact]
    public async Task Login_SameCodeTwice_ReplayRefused()
    {
        var (secret, _) = await EnableAsync();
        var service = Service();
        _clock.Now = _clock.Now.AddSeconds(30);
        var code = CodeFor(secret);

        Assert.Equal(7, await service.VerifyLoginAsync(await service.CreateLoginChallengeAsync(7), code));
        var second = await service.CreateLoginChallengeAsync(7);
        Assert.Equal("invalid_code", (await Fails(() => service.VerifyLoginAsync(second, code))).Code);
    }

    [Fact]
    public async Task Login_ExpiredToken_Refused()
    {
        var (secret, _) = await EnableAsync();
        var service = Service();
        var token = await service.CreateLoginChallengeAsync(7);
        _clock.Now = _clock.Now.AddMinutes(6);
        Assert.Equal("mfa_token_invalid", (await Fails(() => service.VerifyLoginAsync(token, CodeFor(secret)))).Code);
    }

    [Fact]
    public async Task Login_FiveWrongCodes_ThenEvenTheRightOneFails()
    {
        var (secret, _) = await EnableAsync();
        var service = Service();
        var token = await service.CreateLoginChallengeAsync(7);
        _clock.Now = _clock.Now.AddSeconds(30);

        for (var i = 0; i < IMfaService.MaxChallengeAttempts; i++)
            Assert.Equal("invalid_code", (await Fails(() => service.VerifyLoginAsync(token, "000000"))).Code);
        Assert.Equal("mfa_token_invalid", (await Fails(() => service.VerifyLoginAsync(token, CodeFor(secret)))).Code);
    }

    [Fact]
    public async Task Login_FourWrongThenRight_Works()
    {
        var (secret, _) = await EnableAsync();
        var service = Service();
        var token = await service.CreateLoginChallengeAsync(7);
        _clock.Now = _clock.Now.AddSeconds(30);

        for (var i = 0; i < IMfaService.MaxChallengeAttempts - 1; i++)
            await Fails(() => service.VerifyLoginAsync(token, "000000"));
        Assert.Equal(7, await service.VerifyLoginAsync(token, CodeFor(secret)));
    }

    [Fact]
    public async Task Login_BackupCode_OnlyOnce_Audited()
    {
        var (_, codes) = await EnableAsync();
        var service = Service();

        Assert.Equal(7, await service.VerifyLoginAsync(await service.CreateLoginChallengeAsync(7), codes[0].ToUpperInvariant()));
        var second = await service.CreateLoginChallengeAsync(7);
        Assert.Equal("invalid_code", (await Fails(() => service.VerifyLoginAsync(second, codes[0]))).Code);
        Assert.Equal(9, (await service.GetStatusAsync(7)).BackupCodesLeft);
        _audit.Verify(a => a.LogAsync(7, "ana", 3, "MfaBackupCodeUsed", "User", 7, "ana", null), Times.Once);
    }

    [Fact]
    public async Task Login_KeyRemovedAfterEnable_FailsClosed()
    {
        var (secret, _) = await EnableAsync();
        var token = await Service().CreateLoginChallengeAsync(7);
        _settings[IMfaService.KeyConfigName] = null;

        var ex = await Fails(() => Service().VerifyLoginAsync(token, CodeFor(secret, 1)));
        Assert.Equal(503, ex.Status);
        Assert.Equal(503, (await Fails(() => Service().CreateLoginChallengeAsync(7))).Status);
    }

    [Fact]
    public async Task Login_KeyRotated_FailsClosedNotOpen()
    {
        var (secret, _) = await EnableAsync();
        var token = await Service().CreateLoginChallengeAsync(7);
        _settings[IMfaService.KeyConfigName] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        Assert.Equal("mfa_unavailable", (await Fails(() => Service().VerifyLoginAsync(token, CodeFor(secret, 1)))).Code);
    }

    [Fact]
    public async Task Disable_WithTotp_RemovesEverythingAndAudits()
    {
        var (secret, _) = await EnableAsync();
        await Service().DisableAsync(7, CodeFor(secret, 1));

        Assert.False((await Service().GetStatusAsync(7)).Enabled);
        Assert.Empty(await _db.UserMfaBackupCodes.ToListAsync());
        _audit.Verify(a => a.LogAsync(7, "ana", 3, "MfaDisabled", "User", 7, "ana",
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
    }

    [Fact]
    public async Task Disable_WithBackupCode_WorksEvenWithoutTheKey()
    {
        var (_, codes) = await EnableAsync();
        _settings[IMfaService.KeyConfigName] = null;
        await Service().DisableAsync(7, codes[3]);
        Assert.False(await Service().IsEnabledAsync(7));
    }

    [Fact]
    public async Task Disable_WrongCode_AndNotEnabled()
    {
        Assert.Equal("mfa_not_enabled", (await Fails(() => Service().DisableAsync(7, "123456"))).Code);
        await EnableAsync();
        Assert.Equal("invalid_code", (await Fails(() => Service().DisableAsync(7, "zzzz-zzzz"))).Code);
        Assert.True(await Service().IsEnabledAsync(7));
    }

    [Fact]
    public async Task Reset_SuperAdminOnly_Audited()
    {
        await EnableAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service().ResetAsync(7, Professor));

        await Service().ResetAsync(7, Root);

        Assert.False(await Service().IsEnabledAsync(7));
        _audit.Verify(a => a.LogAsync(1, "root", 3, "MfaReset", "User", 7, "ana",
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
    }

    [Fact]
    public async Task Reset_UnknownUser_NotFound()
    {
        Assert.Equal(404, (await Fails(() => Service().ResetAsync(99, Root))).Status);
    }
}
