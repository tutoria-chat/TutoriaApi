using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// Provas "Avançado": the institution's REST endpoint that receives released grades.
/// Super admins, or the institution's own admins (the service checks the institution).
/// </summary>
[ApiController]
[Route("api/universities/{universityId:int}/grade-push")]
[Authorize(Policy = "AdminOrAbove")]
public class GradePushController : ControllerBase
{
    private readonly IGradePushSettingsService _settings;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<GradePushController> _logger;

    public GradePushController(IGradePushSettingsService settings, ICurrentUserService currentUser,
        ILogger<GradePushController> logger)
    {
        _settings = settings;
        _currentUser = currentUser;
        _logger = logger;
    }

    public class GradePushUpdateRequest
    {
        public string? Url { get; set; }
        public bool Enabled { get; set; }
    }

    [HttpGet]
    public Task<IActionResult> Get(int universityId)
        => Run(async user => Ok(await _settings.GetAsync(universityId, user)));

    [HttpPut]
    public Task<IActionResult> Update(int universityId, [FromBody] GradePushUpdateRequest request)
        => Run(async user => Ok(await _settings.UpdateAsync(universityId, request.Url, request.Enabled, user)));

    /// <summary>Generates a new signing secret (the previous one stops working). Shown only in this response.</summary>
    [HttpPost("secret")]
    public Task<IActionResult> RotateSecret(int universityId)
        => Run(async user => Ok(new { secret = await _settings.RotateSecretAsync(universityId, user) }));

    /// <summary>Sends a signed "test" event now and returns what the institution's system answered.</summary>
    [HttpPost("test")]
    public Task<IActionResult> Test(int universityId)
        => Run(async user => Ok(await _settings.SendTestAsync(universityId, user)));

    private async Task<IActionResult> Run(Func<User, Task<IActionResult>> action)
    {
        try
        {
            return await action(_currentUser.GetCurrentUser());
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return StatusCode(503, new { code = "grade_push_unavailable", message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Grade push settings error");
            return StatusCode(500, new { message = "Erro ao processar a integração de notas." });
        }
    }
}
