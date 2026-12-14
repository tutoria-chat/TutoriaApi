using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Helpers;
using TutoriaApi.Web.API.Controllers;
using Xunit;

namespace TutoriaApi.Tests.Unit.Controllers;

/// <summary>MfaController, ImpersonationController and JwksController: mapping of results and errors.</summary>
public class IdentityControllersTests
{
    private static readonly User Manager = new()
    {
        UserId = 2, Username = "m", Email = "m@t.com", FirstName = "M", LastName = "G", UserType = "manager", UniversityId = 1,
    };

    private static string Body(IActionResult result) => JsonSerializer.Serialize(((ObjectResult)result).Value);

    private static int Status(IActionResult result) => result switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => -1,
    };

    // ─── MFA ────────────────────────────────────────────────────────────

    private readonly Mock<IMfaService> _mfa = new();
    private readonly Mock<ICurrentUserService> _currentUser = new();

    private MfaController Mfa()
    {
        _currentUser.Setup(c => c.GetUserId()).Returns(2);
        _currentUser.Setup(c => c.GetCurrentUser()).Returns(Manager);
        return new MfaController(_mfa.Object, _currentUser.Object, Mock.Of<ILogger<MfaController>>());
    }

    [Fact]
    public async Task Mfa_Status_ContractShape()
    {
        _mfa.Setup(m => m.GetStatusAsync(2)).ReturnsAsync(new MfaStatus(true, true, new DateTime(2026, 12, 1), 9));
        var result = await Mfa().Status();
        Assert.Equal(200, Status(result));
        Assert.Equal("{\"available\":true,\"enabled\":true,\"enabledAt\":\"2026-12-01T00:00:00\",\"backupCodesLeft\":9}", Body(result));
    }

    [Fact]
    public async Task Mfa_Setup_Unavailable_503WithCode()
    {
        _mfa.Setup(m => m.SetupAsync(2)).ThrowsAsync(ApiErrorException.MfaUnavailable());
        var result = await Mfa().Setup();
        Assert.Equal(503, Status(result));
        Assert.Contains("\"code\":\"mfa_unavailable\"", Body(result));
    }

    [Fact]
    public async Task Mfa_Enable_ReturnsBackupCodes()
    {
        _mfa.Setup(m => m.EnableAsync(2, "123456")).ReturnsAsync(new List<string> { "abcd-efgh" });
        var result = await Mfa().Enable(new MfaCodeRequest { Code = "123456" });
        Assert.Equal("{\"backupCodes\":[\"abcd-efgh\"]}", Body(result));
    }

    [Fact]
    public async Task Mfa_Disable_204_AndWrongCode400()
    {
        Assert.IsType<NoContentResult>(await Mfa().Disable(new MfaCodeRequest { Code = "123456" }));
        _mfa.Setup(m => m.DisableAsync(2, "000000")).ThrowsAsync(new ApiErrorException(400, "invalid_code", "x"));
        Assert.Equal(400, Status(await Mfa().Disable(new MfaCodeRequest { Code = "000000" })));
    }

    [Fact]
    public async Task Mfa_Reset_NotSuperAdmin_403_Unexpected_500()
    {
        _mfa.Setup(m => m.ResetAsync(5, Manager)).ThrowsAsync(new UnauthorizedAccessException());
        Assert.Equal(403, Status(await Mfa().Reset(5)));
        _mfa.Setup(m => m.ResetAsync(6, Manager)).ThrowsAsync(new Exception("db"));
        Assert.Equal(500, Status(await Mfa().Reset(6)));
    }

    // ─── Impersonation ──────────────────────────────────────────────────

    private readonly Mock<IImpersonationService> _impersonation = new();

    private ImpersonationController Impersonation(params Claim[] claims)
    {
        var controller = new ImpersonationController(_impersonation.Object, Mock.Of<ILogger<ImpersonationController>>());
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) },
        };
        return controller;
    }

    [Fact]
    public async Task Impersonate_Start_ContractShape()
    {
        var target = new User
        {
            UserId = 3, Username = "p", Email = "p@t.com", FirstName = "P", LastName = "R", UserType = "professor", UniversityId = 1,
        };
        _impersonation.Setup(i => i.StartAsync(2, 3, "motivo ok"))
            .ReturnsAsync(new ImpersonationStart("tok", new DateTime(2026, 12, 14, 13, 0, 0, DateTimeKind.Utc), target, 9));

        var result = await Impersonation(new Claim(ClaimTypes.NameIdentifier, "2"))
            .Start(new ImpersonateRequest { UserId = 3, Reason = "motivo ok" });

        Assert.Equal(200, Status(result));
        var body = Body(result);
        Assert.Contains("\"accessToken\":\"tok\"", body);
        Assert.Contains("\"expiresAt\":\"2026-12-14T13:00:00Z\"", body);
        Assert.Contains("\"userId\":3", body);
        Assert.DoesNotContain("refresh", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Impersonate_Start_Refused_CodeAndStatus()
    {
        _impersonation.Setup(i => i.StartAsync(2, 5, "motivo ok"))
            .ThrowsAsync(new ApiErrorException(403, "impersonation_not_allowed", "x"));
        var result = await Impersonation(new Claim(ClaimTypes.NameIdentifier, "2"))
            .Start(new ImpersonateRequest { UserId = 5, Reason = "motivo ok" });
        Assert.Equal(403, Status(result));
        Assert.Contains("impersonation_not_allowed", Body(result));
    }

    [Fact]
    public async Task Impersonate_Stop_WithoutImpersonation_400()
    {
        var result = await Impersonation(new Claim(ClaimTypes.NameIdentifier, "2")).Stop();
        Assert.Equal(400, Status(result));
        Assert.Contains("not_impersonating", Body(result));
    }

    [Fact]
    public async Task Impersonate_Stop_EndsTheTokensSession()
    {
        var result = await Impersonation(
            new Claim(ClaimTypes.NameIdentifier, "3"),
            new Claim(ImpersonationClaims.ImpersonatorId, "2"),
            new Claim(ImpersonationClaims.SessionId, "9")).Stop();

        Assert.IsType<NoContentResult>(result);
        _impersonation.Verify(i => i.StopAsync(2, 3, 9), Times.Once);
    }

    // ─── JWKS ───────────────────────────────────────────────────────────

    [Fact]
    public void Jwks_NotConfigured_EmptySet()
    {
        var keys = JwtSigningKeys.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SecretKey"] = "unit-test-secret-key-that-is-long-enough-123456" })
            .Build());
        var controller = new JwksController(keys) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

        var result = controller.Get();

        Assert.Equal("{\"keys\":[]}", Body(result));
        Assert.Equal("public, max-age=300", controller.Response.Headers.CacheControl.ToString());
    }
}
