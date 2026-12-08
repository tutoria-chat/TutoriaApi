using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.Auth;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// External automation API for grading — authenticated by the <c>X-Api-Key</c> header
/// (not JWT). Lets an LMS/Moodle integration submit answers for grading and poll for the
/// resulting CSV, matching courses by their external (LMS) course id + university id.
/// </summary>
[ApiController]
[Route("api/external/grading")]
[ExternalApiKey]
public class ExternalGradingController : ControllerBase
{
    private readonly IGradingJobService _gradingService;
    private readonly IGradingModeService _gradingModeService;
    private readonly ILogger<ExternalGradingController> _logger;
    private readonly IGradingLimitService? _limits;

    private const long MaxBodyBytes = 10 * 1024 * 1024; // 10 MB

    public ExternalGradingController(
        IGradingJobService gradingService,
        IGradingModeService gradingModeService,
        ILogger<ExternalGradingController> logger,
        IGradingLimitService? limits = null)
    {
        _gradingService = gradingService;
        _gradingModeService = gradingModeService;
        _logger = logger;
        _limits = limits;
    }

    /// <summary>
    /// Re-analysis usage of one quiz, so the plugin can warn before a repeat:
    /// re-analyses in the last 24 hours and in total, the limits, and the last run.
    /// </summary>
    [HttpGet("{universityId:int}/{externalCourseId:int}/usage")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> GetUsage(int universityId, int externalCourseId, [FromQuery] int quizcmid)
    {
        if (quizcmid <= 0)
            return BadRequest(new { message = "quizcmid is required" });
        if (_limits == null)
            return StatusCode(503, new { message = "Grading limits are not available" });
        try
        {
            var u = await _limits.GetQuizUsageAsync(universityId, externalCourseId, quizcmid);
            return Ok(new
            {
                runs = u.Runs,
                reanalysesToday = u.ReanalysesToday,
                reanalysesTotal = u.ReanalysesTotal,
                dailyLimit = u.DailyLimit,
                totalLimit = u.TotalLimit,
                extraGranted = u.ExtraGranted,
                analysedAnswers = u.AnalysedAnswers,
                lastRunAt = u.LastRunAt,
                nextDailySlotAt = u.NextDailySlotAt,
            });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "External grading usage failed (university {U}, externalCourse {C})", universityId, externalCourseId);
            return StatusCode(500, new { message = "An error occurred while reading the grading usage" });
        }
    }

    /// <summary>True when the caller authenticated with the institution's own key
    /// (set by <see cref="ExternalApiKeyAttribute"/>), not the legacy shared key.</summary>
    private bool UsedInstitutionKey()
        => HttpContext?.Items.ContainsKey(ExternalApiKeyAttribute.UniversityIdItemKey) == true;

    /// <summary>
    /// What the grading assistant should do for this institution. <c>gradingMode</c> is
    /// the mode that applies to jobs sent with THIS key: "feedback" (drafts only, never a
    /// grade) or "score" (the AI also suggests a grade; corporate institutions only).
    /// </summary>
    [HttpGet("{universityId:int}/config")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> GetConfig(int universityId)
    {
        try
        {
            var institutionKey = UsedInstitutionKey();
            var state = await _gradingModeService.GetForExternalAsync(universityId, institutionKey);
            return Ok(new
            {
                universityId = state.UniversityId,
                institutionType = state.InstitutionType,
                gradingMode = state.EffectiveMode,
                // Score is configured but this key cannot use it — tell the admin why.
                needsInstitutionKey = state.GradingMode == "score" && state.EffectiveMode != "score" && !institutionKey,
                // MEC institution: the plugin must make the professor read each answer before the
                // suggestion, never pre-fill the grade, and confirm each answer (Resolução CNE/CP 1/2026).
                educationInstitution = state.EducationInstitution,
                guardedScore = state.GuardedScore,
            });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "External grading config failed (university {U})", universityId);
            return StatusCode(500, new { message = "An error occurred while reading the grading configuration" });
        }
    }

    /// <summary>
    /// Start a grading job. Body = the submissions JSON (same shape as the dashboard upload).
    /// Returns 202 with the job id to poll.
    /// </summary>
    [HttpPost("{universityId:int}/{externalCourseId:int}")]
    [Consumes("application/json")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<ActionResult> StartGrading(
        int universityId,
        int externalCourseId,
        [FromQuery] string? criteria = null,
        [FromQuery] string? filename = null,
        [FromQuery] string? coursename = null)
    {
        try
        {
            using var ms = new MemoryStream();
            await Request.Body.CopyToAsync(ms, HttpContext.RequestAborted);
            if (ms.Length == 0)
                return BadRequest(new { message = "Request body (submissions JSON) is required" });
            if (ms.Length > MaxBodyBytes)
                return BadRequest(new { message = "Submissions JSON exceeds the 10 MB limit" });
            ms.Position = 0;

            var job = await _gradingService.CreateExternalJobAsync(
                universityId, externalCourseId, ms, filename, criteria, coursename, UsedInstitutionKey());

            return Accepted(new
            {
                jobId = job.Id,
                status = job.Status,
                gradingMode = job.GradingMode,
                message = "Grading started. Poll the GET endpoint with this jobId until the CSV is ready.",
            });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (GradingLimitExceededException ex)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new { message = ex.Message, code = "reanalysis_limit" });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "External grading start failed (university {U}, externalCourse {C})", universityId, externalCourseId);
            return StatusCode(500, new { message = "An error occurred while starting grading" });
        }
    }

    /// <summary>
    /// Poll a grading job. While it's still grading, returns 202 with a status message.
    /// When complete, returns the grading CSV. Scoped to the course (external id + university).
    /// </summary>
    [HttpGet("{universityId:int}/{externalCourseId:int}/{jobId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<ActionResult> GetResult(int universityId, int externalCourseId, int jobId)
    {
        try
        {
            var job = await _gradingService.GetExternalJobAsync(universityId, externalCourseId, jobId);
            if (job == null)
                return NotFound(new { message = "Grading job not found for this course" });

            if (job.Status == "failed")
                return StatusCode(StatusCodes.Status422UnprocessableEntity, new
                {
                    status = "failed",
                    message = job.ErrorMessage ?? "Grading failed.",
                });

            if (job.Status != "completed")
                return Accepted(new
                {
                    status = job.Status, // pending | processing
                    message = "Still grading — try again soon.",
                    processed = job.ProcessedSubmissions,
                    total = job.TotalSubmissions,
                });

            var bytes = await _gradingService.GetResultBytesAsync(job);
            if (bytes == null)
                return Accepted(new { status = "processing", message = "Still grading — try again soon." });

            return File(bytes, "text/csv", $"grading-{externalCourseId}-{jobId}.csv");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "External grading poll failed (job {JobId})", jobId);
            return StatusCode(500, new { message = "An error occurred while fetching the grading result" });
        }
    }
}
