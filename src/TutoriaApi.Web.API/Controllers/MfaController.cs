using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.Auth;

namespace TutoriaApi.Web.API.Controllers;

public class MfaCodeRequest
{
    [Required]
    [MaxLength(32)]
    public string Code { get; set; } = "";
}

/// <summary>
/// Staff TOTP MFA of the signed-in user (status, setup, enable, disable) and the super admin reset.
/// The login step that asks for the code is <c>POST api/auth/mfa/verify</c> (AuthController).
/// </summary>
[ApiController]
[Route("api/auth/mfa")]
[Authorize]
[NotDuringImpersonation]
public class MfaController : ControllerBase
{
    private readonly IMfaService _mfa;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<MfaController> _logger;

    public MfaController(IMfaService mfa, ICurrentUserService currentUser, ILogger<MfaController> logger)
    {
        _mfa = mfa;
        _currentUser = currentUser;
        _logger = logger;
    }

    private async Task<IActionResult> Run(Func<Task<IActionResult>> action, string what)
    {
        try
        {
            return await action();
        }
        catch (ApiErrorException ex)
        {
            return StatusCode(ex.Status, new { code = ex.Code, message = ex.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(403, new { code = "forbidden", message = "Você não tem permissão para esta ação." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MFA endpoint failed while {What}", what);
            return StatusCode(500, new { code = "server_error", message = "Algo deu errado. Tente de novo." });
        }
    }

    /// <summary>{ available, enabled, enabledAt, backupCodesLeft }</summary>
    [HttpGet("status")]
    public Task<IActionResult> Status() => Run(async () =>
    {
        var s = await _mfa.GetStatusAsync(_currentUser.GetUserId());
        return Ok(new { available = s.Available, enabled = s.Enabled, enabledAt = s.EnabledAt, backupCodesLeft = s.BackupCodesLeft });
    }, "reading the status");

    /// <summary>{ secret, otpauthUri } — pending until enable.</summary>
    [HttpPost("setup")]
    public Task<IActionResult> Setup() => Run(async () =>
    {
        var setup = await _mfa.SetupAsync(_currentUser.GetUserId());
        return Ok(new { secret = setup.Secret, otpauthUri = setup.OtpAuthUri });
    }, "setting up");

    /// <summary>{ backupCodes: string[] } — shown once.</summary>
    [HttpPost("enable")]
    public Task<IActionResult> Enable([FromBody] MfaCodeRequest request) => Run(async () =>
        Ok(new { backupCodes = await _mfa.EnableAsync(_currentUser.GetUserId(), request.Code) }), "enabling");

    /// <summary>TOTP or backup code → 204.</summary>
    [HttpPost("disable")]
    public Task<IActionResult> Disable([FromBody] MfaCodeRequest request) => Run(async () =>
    {
        await _mfa.DisableAsync(_currentUser.GetUserId(), request.Code);
        return NoContent();
    }, "disabling");

    /// <summary>Super admin: removes the user's MFA (lost device). Audit-logged.</summary>
    [HttpPost("/api/users/{id:int}/mfa/reset")]
    [Authorize(Policy = "SuperAdminOnly")]
    public Task<IActionResult> Reset(int id) => Run(async () =>
    {
        await _mfa.ResetAsync(id, _currentUser.GetCurrentUser());
        return NoContent();
    }, "resetting");
}
