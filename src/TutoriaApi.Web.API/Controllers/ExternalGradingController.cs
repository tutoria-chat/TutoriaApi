using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Exceptions;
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
    private readonly ICorrectionService? _corrections;

    private const long MaxBodyBytes = 10 * 1024 * 1024; // 10 MB

    public ExternalGradingController(
        IGradingJobService gradingService,
        IGradingModeService gradingModeService,
        ILogger<ExternalGradingController> logger,
        ICorrectionService? corrections = null)
    {
        _gradingService = gradingService;
        _gradingModeService = gradingModeService;
        _logger = logger;
        _corrections = corrections;
    }

    /// <summary>
    /// Legacy usage shape for plugin versions before 1.12 (per quiz). Mapped from the per-test rule:
    /// the busiest test of the quiz and its mode's limits.
    /// </summary>
    [HttpGet("{universityId:int}/{externalCourseId:int}/usage")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> GetUsage(int universityId, int externalCourseId, [FromQuery] int quizcmid)
    {
        if (quizcmid <= 0)
            return BadRequest(new { message = "quizcmid is required" });
        if (_corrections == null)
            return StatusCode(503, new { message = "Grading limits are not available" });
        try
        {
            var u = await _corrections.GetExternalQuizUsageAsync(universityId, externalCourseId, quizcmid);
            return Ok(new
            {
                runs = u.Tests.Count,
                reanalysesToday = u.Tests.Select(t => t.AnalysesToday).DefaultIfEmpty(0).Max(),
                reanalysesTotal = u.Tests.Select(t => t.AnalysesTotal).DefaultIfEmpty(0).Max(),
                dailyLimit = u.Limits.PerDay,
                totalLimit = u.Limits.Total,
                extraGranted = 0,
                analysedAnswers = u.Tests.Count,
                lastRunAt = u.Tests.Max(t => t.LastAnalysedAt),
                nextDailySlotAt = u.Tests.Max(t => t.AvailableAt),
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

    /// <summary>
    /// Corrections of one quiz (plugin 1.12+): the mode's per-test limits, the Licensed balance (null when there
    /// is none) and each student test's analyses today and in total, with when it frees up.
    /// </summary>
    [HttpGet("{universityId:int}/{externalCourseId:int}/corrections")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> GetCorrections(int universityId, int externalCourseId, [FromQuery] int quizcmid)
    {
        if (quizcmid <= 0)
            return BadRequest(new { message = "quizcmid is required" });
        if (_corrections == null)
            return StatusCode(503, new { message = "Corrections are not available" });
        try
        {
            var u = await _corrections.GetExternalQuizUsageAsync(universityId, externalCourseId, quizcmid);
            return Ok(new
            {
                limits = new { perDay = u.Limits.PerDay, total = u.Limits.Total },
                maxOpenQuestions = Core.Pricing.PricingCatalog.MaxOpenQuestionsPerTest,
                balance = u.Balance == null ? null : new { included = u.Balance.Included + u.Balance.TopUps, used = u.Balance.Used, left = u.Balance.Left },
                tests = u.Tests.Select(t => new
                {
                    attempt = t.AttemptKey.StartsWith("attempt:") ? t.AttemptKey[8..] : t.AttemptKey,
                    analysesToday = t.AnalysesToday,
                    analysesTotal = t.AnalysesTotal,
                    availableAt = t.AvailableAt,
                    atLimit = t.AnalysesTotal >= u.Limits.Total || t.AnalysesToday >= u.Limits.PerDay,
                }),
            });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "External corrections usage failed (university {U}, externalCourse {C})", universityId, externalCourseId);
            return StatusCode(500, new { message = "An error occurred while reading the corrections" });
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
                corrections = CorrectionsView(job.Corrections),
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
        catch (ApiErrorException ex)
        {
            // 429 correction_attempt_limit | correction_allowance_exhausted, with the tests that were skipped.
            return StatusCode(ex.Status, new { message = ex.Message, code = ex.Code, details = (ex as PricingRuleException)?.Details });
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

    /// <summary>What the plugin shows after starting: tests analysed, skipped (with why and until when), answers
    /// over the 10-question limit and the balance left (null without a balance).</summary>
    internal static object? CorrectionsView(CorrectionRunSummary? s) => s == null ? null : new
    {
        testsAnalysed = s.TestsAnalysed,
        newCorrections = s.NewCorrections,
        regrades = s.Regrades,
        answersOverQuestionLimit = s.AnswersOverQuestionLimit,
        maxOpenQuestions = Core.Pricing.PricingCatalog.MaxOpenQuestionsPerTest,
        balanceLeft = s.BalanceLeft,
        skipped = s.Skipped.Select(k => new
        {
            attempt = k.AttemptKey.StartsWith("attempt:") ? k.AttemptKey[8..] : k.AttemptKey,
            student = k.Student,
            reason = k.Reason,
            availableAt = k.AvailableAt,
        }),
    };
}
