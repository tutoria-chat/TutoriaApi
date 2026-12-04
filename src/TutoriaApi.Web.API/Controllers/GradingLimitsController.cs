using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// AI grading re-analysis limits of an institution (Tutoria staff only): the daily and
/// total limits per quiz, usage per quiz, and paid extra re-analyses for one quiz.
/// </summary>
[ApiController]
[Route("api/universities/{id:int}/grading-limits")]
[Authorize(Policy = "SuperAdminOnly")]
public class GradingLimitsController : ControllerBase
{
    private readonly IGradingLimitService _limits;
    private readonly ICurrentUserService _currentUser;
    private readonly IAuditLogService _audit;
    private readonly ILogger<GradingLimitsController> _logger;

    public GradingLimitsController(IGradingLimitService limits, ICurrentUserService currentUser,
        IAuditLogService audit, ILogger<GradingLimitsController> logger)
    {
        _limits = limits;
        _currentUser = currentUser;
        _audit = audit;
        _logger = logger;
    }

    [HttpGet]
    public async Task<ActionResult> Get(int id)
    {
        try
        {
            var o = await _limits.GetOverviewAsync(id);
            return Ok(new
            {
                dailyLimit = o.DailyLimit,
                totalLimit = o.TotalLimit,
                quizzes = o.Quizzes,
                extras = o.Extras.Select(e => new
                {
                    e.Id, e.ExternalCourseId, e.ExternalQuizId, e.ExtraReanalyses, e.PriceBRL, e.Note,
                    e.GrantedByUserId, e.CreatedAt,
                }),
            });
        }
        catch (KeyNotFoundException) { return NotFound(new { message = "University not found" }); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reading grading limits for university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPut]
    public async Task<ActionResult> Update(int id, [FromBody] GradingLimitsUpdateRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            await _limits.SetLimitsAsync(id, request.DailyLimit, request.TotalLimit);
            var user = _currentUser.GetCurrentUser();
            await _audit.LogAsync(user.UserId, user.Username, id, "Update", "GradingLimits", id, null,
                new Dictionary<string, (object? OldValue, object? NewValue)>
                {
                    ["DailyLimit"] = (null, request.DailyLimit),
                    ["TotalLimit"] = (null, request.TotalLimit),
                });
            return NoContent();
        }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        catch (KeyNotFoundException) { return NotFound(new { message = "University not found" }); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating grading limits for university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPost("extras")]
    public async Task<ActionResult> Grant(int id, [FromBody] GradingExtraGrantRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var user = _currentUser.GetCurrentUser();
            var row = await _limits.GrantExtraAsync(id, request.ExternalCourseId, request.QuizCmid,
                request.ExtraReanalyses, request.PriceBRL, request.Note, user.UserId);
            await _audit.LogAsync(user.UserId, user.Username, id, "Create", "GradingExtraAllowance", row.Id, null,
                new Dictionary<string, (object? OldValue, object? NewValue)>
                {
                    ["Quiz"] = (null, $"{request.ExternalCourseId}/{request.QuizCmid}"),
                    ["ExtraReanalyses"] = (null, request.ExtraReanalyses),
                    ["PriceBRL"] = (null, request.PriceBRL),
                });
            return Ok(new { row.Id });
        }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error granting grading extras for university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpDelete("extras/{extraId:int}")]
    public async Task<ActionResult> DeleteExtra(int id, int extraId)
    {
        try
        {
            if (!await _limits.DeleteExtraAsync(id, extraId))
                return NotFound(new { message = "Extra not found" });
            var user = _currentUser.GetCurrentUser();
            await _audit.LogAsync(user.UserId, user.Username, id, "Delete", "GradingExtraAllowance", extraId, null);
            return NoContent();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting grading extra {Extra} for university {Id}", extraId, id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }
}

public class GradingLimitsUpdateRequest
{
    [Range(1, 50, ErrorMessage = "The daily limit must be between 1 and 50")]
    public int DailyLimit { get; set; }

    [Range(1, 500, ErrorMessage = "The total limit must be between 1 and 500")]
    public int TotalLimit { get; set; }
}

public class GradingExtraGrantRequest
{
    [Range(1, int.MaxValue)]
    public int ExternalCourseId { get; set; }

    [Range(1, int.MaxValue)]
    public int QuizCmid { get; set; }

    [Range(1, 500, ErrorMessage = "Extra re-analyses must be between 1 and 500")]
    public int ExtraReanalyses { get; set; }

    [Range(typeof(decimal), "0", "1000000", ErrorMessage = "Price must be zero or more")]
    public decimal PriceBRL { get; set; }

    [MaxLength(500)]
    public string? Note { get; set; }
}
