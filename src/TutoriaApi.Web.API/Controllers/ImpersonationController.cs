using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.Auth;

namespace TutoriaApi.Web.API.Controllers;

public class ImpersonateRequest
{
    [Required]
    public int UserId { get; set; }

    public string? Reason { get; set; }
}

/// <summary>"Entrar como": start (super admins, managers) and stop. See IImpersonationService.</summary>
[ApiController]
[Route("api/auth/impersonate")]
[Authorize]
public class ImpersonationController : ControllerBase
{
    private readonly IImpersonationService _impersonation;
    private readonly ILogger<ImpersonationController> _logger;

    public ImpersonationController(IImpersonationService impersonation, ILogger<ImpersonationController> logger)
    {
        _impersonation = impersonation;
        _logger = logger;
    }

    private int CurrentUserId => int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;

    /// <summary>{ accessToken, expiresAt, user } — 60 minutes, no refresh token.</summary>
    [HttpPost]
    [NotDuringImpersonation]
    public async Task<IActionResult> Start([FromBody] ImpersonateRequest request)
    {
        try
        {
            var started = await _impersonation.StartAsync(CurrentUserId, request.UserId, request.Reason);
            var u = started.User;
            return Ok(new
            {
                accessToken = started.AccessToken,
                expiresAt = started.ExpiresAt,
                user = new
                {
                    userId = u.UserId,
                    username = u.Username,
                    email = u.Email,
                    firstName = u.FirstName,
                    lastName = u.LastName,
                    userType = u.UserType,
                    universityId = u.UniversityId,
                },
            });
        }
        catch (ApiErrorException ex)
        {
            return StatusCode(ex.Status, new { code = ex.Code, message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error starting impersonation of user {UserId}", request.UserId);
            return StatusCode(500, new { code = "server_error", message = "Algo deu errado. Tente de novo." });
        }
    }

    /// <summary>Ends the impersonation the calling token belongs to (204). The token stops working.</summary>
    [HttpPost("stop")]
    public async Task<IActionResult> Stop()
    {
        try
        {
            if (!int.TryParse(User.FindFirst(ImpersonationClaims.ImpersonatorId)?.Value, out var impersonatorId)
                || !int.TryParse(User.FindFirst(ImpersonationClaims.SessionId)?.Value, out var sessionId))
            {
                return BadRequest(new { code = "not_impersonating", message = "Não há uma sessão de \"Entrar como\" ativa." });
            }

            await _impersonation.StopAsync(impersonatorId, CurrentUserId, sessionId);
            return NoContent();
        }
        catch (ApiErrorException ex)
        {
            return StatusCode(ex.Status, new { code = ex.Code, message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error ending impersonation");
            return StatusCode(500, new { code = "server_error", message = "Algo deu errado. Tente de novo." });
        }
    }
}
