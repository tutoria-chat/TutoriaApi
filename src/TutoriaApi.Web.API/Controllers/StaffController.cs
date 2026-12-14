using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.DTOs;
using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// Staff home ("what needs me today") and the corrections inbox, scoped by ICourseAccessService.
/// Super admins pass <c>?universityId=</c>; without it they get empty lists.
/// </summary>
[ApiController]
[Route("api/staff")]
[Authorize(Policy = "ProfessorOrAbove")]
public class StaffController : ControllerBase
{
    private readonly IStaffWorkspaceService _service;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<StaffController> _logger;

    public StaffController(IStaffWorkspaceService service, ICurrentUserService currentUser, ILogger<StaffController> logger)
    {
        _service = service;
        _currentUser = currentUser;
        _logger = logger;
    }

    /// <summary>Disciplines with counts and setup checklist, pending reviews (10) and the next 14 days.</summary>
    [HttpGet("home")]
    [ProducesResponseType(typeof(StaffHomeResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHome([FromQuery] int? universityId)
    {
        try
        {
            return Ok(await _service.GetHomeAsync(_currentUser.GetCurrentUser(), universityId));
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(403, new { code = "forbidden", message = "Você não tem acesso a esta área." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading the staff home");
            return StatusCode(500, new { code = "server_error", message = "Não foi possível carregar o início. Tente de novo." });
        }
    }

    /// <summary>Exam attempts waiting for review and open grade appeals, oldest first.</summary>
    [HttpGet("corrections")]
    [ProducesResponseType(typeof(StaffCorrectionsResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCorrections([FromQuery] int? courseId, [FromQuery] string? kind,
        [FromQuery] int page = 1, [FromQuery] int size = IStaffWorkspaceService.DefaultPageSize,
        [FromQuery] int? universityId = null)
    {
        try
        {
            return Ok(await _service.GetCorrectionsAsync(_currentUser.GetCurrentUser(), universityId, courseId, kind, page, size));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { code = "invalid_kind", message = ex.Message });
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { code = "course_not_found", message = "Disciplina não encontrada." });
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(403, new { code = "forbidden", message = "Você não tem acesso a esta disciplina." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading the corrections inbox");
            return StatusCode(500, new { code = "server_error", message = "Não foi possível carregar as correções. Tente de novo." });
        }
    }
}
