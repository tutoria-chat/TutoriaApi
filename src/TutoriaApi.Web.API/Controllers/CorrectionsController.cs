using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.DTOs;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// Corrections of an institution (pricing v3, Tutoria staff only): the per-test limits of its mode, the Licensed
/// balance, usage per quiz/exam and per student test, and the audited reset of a test's attempts.
/// </summary>
[ApiController]
[Route("api/universities/{id:int}/corrections")]
[Authorize(Policy = "SuperAdminOnly")]
public class CorrectionsController : ControllerBase
{
    private readonly ICorrectionService _corrections;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<CorrectionsController> _logger;

    public CorrectionsController(ICorrectionService corrections, ICurrentUserService currentUser,
        ILogger<CorrectionsController> logger)
    {
        _corrections = corrections;
        _currentUser = currentUser;
        _logger = logger;
    }

    [HttpGet]
    public async Task<ActionResult<CorrectionOverviewDto>> Overview(int id)
    {
        try
        {
            return Ok(CorrectionOverviewDto.From(await _corrections.GetOverviewAsync(id)));
        }
        catch (KeyNotFoundException) { return NotFound(new { message = "University not found" }); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reading corrections of university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpGet("tests")]
    public async Task<ActionResult<CorrectionTestsDto>> Tests(int id, [FromQuery] string source, [FromQuery] string quizKey)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(quizKey))
            return BadRequest(new { message = "source and quizKey are required" });
        try
        {
            return Ok(CorrectionTestsDto.From(await _corrections.GetQuizUsageAsync(id, source, quizKey)));
        }
        catch (KeyNotFoundException) { return NotFound(new { message = "University not found" }); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reading correction tests of university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    /// <summary>Starts the attempt count of one student test (attemptKey) or of every test of the quiz again.</summary>
    [HttpPost("reset")]
    public async Task<ActionResult> Reset(int id, [FromBody] ResetCorrectionsRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var count = await _corrections.ResetAsync(id, request.Source, request.QuizKey, request.AttemptKey,
                request.Reason, _currentUser.GetCurrentUser());
            return Ok(new { reset = count });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (ApiErrorException ex) { return StatusCode(ex.Status, new { code = ex.Code, message = ex.Message }); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error resetting corrections of university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }
}
