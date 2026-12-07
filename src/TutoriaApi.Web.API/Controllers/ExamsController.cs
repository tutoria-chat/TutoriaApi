using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;
using TutoriaApi.Web.API.DTOs;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// Provas (graded exams), professor side. Students take exams through tutoria-api (widget).
/// </summary>
[ApiController]
[Route("api/exams")]
[Authorize(Policy = "ProfessorOrAbove")]
public class ExamsController : ControllerBase
{
    private readonly IExamService _exams;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<ExamsController> _logger;

    public ExamsController(IExamService exams, ICurrentUserService currentUser, ILogger<ExamsController> logger)
    {
        _exams = exams;
        _currentUser = currentUser;
        _logger = logger;
    }

    [HttpGet]
    public Task<IActionResult> List([FromQuery] int courseId)
        => Run(async user =>
        {
            if (courseId <= 0) return BadRequest(new { message = "courseId is required" });
            var items = await _exams.ListAsync(courseId, user);
            return Ok(items.Select(e => MapList(e.Exam, e.Attempts, e.Submitted, e.Status)).ToList());
        });

    [HttpGet("{id:int}")]
    public Task<IActionResult> Get(int id)
        => Run(async user =>
        {
            var detail = await _exams.GetAsync(id, user);
            return detail == null ? NotFound(new { message = "Prova não encontrada" }) : Ok(MapDetail(detail));
        });

    [HttpPost]
    public Task<IActionResult> Create([FromBody] ExamUpsertRequest request)
        => Run(async user =>
        {
            if (request.CourseId <= 0) return BadRequest(new { message = "courseId is required" });
            var detail = await _exams.CreateAsync(request.CourseId, ToInput(request), user);
            return StatusCode(201, MapDetail(detail));
        });

    [HttpPut("{id:int}")]
    public Task<IActionResult> Update(int id, [FromBody] ExamUpsertRequest request)
        => Run(async user => Ok(MapDetail(await _exams.UpdateAsync(id, ToInput(request), user))));

    [HttpDelete("{id:int}")]
    public Task<IActionResult> Delete(int id)
        => Run(async user =>
        {
            await _exams.DeleteAsync(id, user);
            return NoContent();
        });

    [HttpPost("{id:int}/visibility")]
    public Task<IActionResult> Visibility(int id, [FromBody] ExamVisibilityRequest request)
        => Run(async user => Ok(MapDetail(await _exams.SetVisibilityAsync(id, request.IsVisible, user))));

    [HttpPost("{id:int}/open")]
    public Task<IActionResult> Open(int id, [FromBody] ExamOpenRequest request)
        => Run(async user => Ok(MapDetail(await _exams.SetOpenAsync(id, request.IsOpen, user))));

    [HttpPost("{id:int}/questions")]
    public Task<IActionResult> AddQuestion(int id, [FromBody] ExamQuestionUpsertRequest request)
        => Run(async user =>
        {
            var q = await _exams.AddQuestionAsync(id, ToInput(request), user);
            return StatusCode(201, MapQuestion(q, null));
        });

    [HttpPut("{id:int}/questions/{questionId:int}")]
    public Task<IActionResult> UpdateQuestion(int id, int questionId, [FromBody] ExamQuestionUpsertRequest request)
        => Run(async user => Ok(MapQuestion(await _exams.UpdateQuestionAsync(id, questionId, ToInput(request), user), null)));

    [HttpDelete("{id:int}/questions/{questionId:int}")]
    public Task<IActionResult> DeleteQuestion(int id, int questionId)
        => Run(async user =>
        {
            await _exams.DeleteQuestionAsync(id, questionId, user);
            return NoContent();
        });

    [HttpPut("{id:int}/questions/order")]
    public Task<IActionResult> Reorder(int id, [FromBody] ExamQuestionOrderRequest request)
        => Run(async user =>
        {
            var list = await _exams.ReorderQuestionsAsync(id, request.QuestionIds, user);
            return Ok(list.Select(q => MapQuestion(q, null)).ToList());
        });

    [HttpPost("{id:int}/questions/import")]
    public Task<IActionResult> Import(int id, [FromBody] ExamImportRequest request)
        => Run(async user =>
        {
            var list = await _exams.ImportFromBankAsync(id, request.QuizIds, request.Points, request.AcknowledgeBankMatch, user);
            return Ok(list.Select(q => MapQuestion(q, null)).ToList());
        });

    [HttpGet("{id:int}/attempts")]
    public Task<IActionResult> Attempts(int id)
        => Run(async user =>
        {
            var rows = await _exams.GetAttemptsAsync(id, user);
            var detail = await _exams.GetAsync(id, user);
            var hasOpen = detail?.Exam.Questions.Any(q => q.Type == ExamRules.TypeOpen) ?? false;
            return Ok(rows.Select(r => new ExamAttemptSummaryDto
            {
                Id = r.Attempt.Id,
                StudentId = r.Attempt.StudentId,
                StudentName = r.StudentName,
                Matricula = r.Matricula,
                AttemptNumber = r.Attempt.AttemptNumber,
                Status = r.EffectiveStatus,
                StartedAt = r.Attempt.StartedAt,
                SubmittedAt = r.Attempt.SubmittedAt,
                DeadlineAt = r.Attempt.DeadlineAt,
                AutoScore = r.Attempt.AutoScore,
                AutoMaxScore = r.Attempt.AutoMaxScore,
                HasOpenQuestions = hasOpen,
                Integrity = new ExamIntegrityDto
                {
                    LeftPage = r.Integrity.Summary.LeftPage,
                    LeftPageSeconds = r.Integrity.Summary.LeftPageSeconds,
                    Paste = r.Integrity.Summary.Paste,
                    PastedChars = r.Integrity.Summary.PastedChars,
                    CopyBlocked = r.Integrity.Summary.CopyBlocked,
                    KeylessInput = r.Integrity.Summary.KeylessInput,
                    FullscreenExit = r.Integrity.Summary.FullscreenExit,
                    AiExtension = r.Integrity.Summary.AiExtension,
                    ConcurrentSession = r.Integrity.Summary.ConcurrentSession,
                    Resumed = r.Integrity.Summary.Resumed,
                },
                Flagged = r.Integrity.Flagged,
            }).ToList());
        });

    [HttpGet("pins")]
    public Task<IActionResult> Pins([FromQuery] int courseId)
        => Run(async user =>
        {
            if (courseId <= 0) return BadRequest(new { message = "courseId is required" });
            var roster = await _exams.GetPinRosterAsync(courseId, user);
            return Ok(roster.Select(r => new ExamPinRosterDto
            {
                StudentId = r.StudentId,
                Name = r.Name,
                Matricula = r.Matricula,
                Email = r.Email,
                HasPin = r.HasPin,
                IssuedAt = r.IssuedAt,
                LockedUntil = r.LockedUntil,
            }).ToList());
        });

    [HttpPost("pins/generate")]
    public Task<IActionResult> GeneratePins([FromBody] ExamPinGenerateRequest request)
        => Run(async user =>
        {
            if (request.CourseId <= 0) return BadRequest(new { message = "courseId is required" });
            var issued = await _exams.GeneratePinsAsync(request.CourseId, request.StudentIds, request.Regenerate,
                request.SendEmail, user);
            // Plain PINs leave the server only in this response.
            Response.Headers.CacheControl = "no-store";
            return Ok(issued.Select(i => new ExamPinIssuedDto
            {
                StudentId = i.StudentId,
                Name = i.Name,
                Matricula = i.Matricula,
                Email = i.Email,
                Pin = i.Pin,
                Emailed = i.Emailed,
            }).ToList());
        });

    [HttpPost("pins/{studentId:int}/unlock")]
    public Task<IActionResult> UnlockPin(int studentId, [FromQuery] int courseId)
        => Run(async user =>
        {
            if (courseId <= 0) return BadRequest(new { message = "courseId is required" });
            await _exams.UnlockPinAsync(courseId, studentId, user);
            return NoContent();
        });

    // ---------------- mapping & errors ----------------

    private async Task<IActionResult> Run(Func<User, Task<IActionResult>> action)
    {
        try
        {
            return await action(_currentUser.GetCurrentUser());
        }
        catch (ExamsNotContractedException ex)
        {
            return StatusCode(403, new { code = "exams_not_contracted", message = ex.Message });
        }
        catch (ExamLockedException ex)
        {
            return Conflict(new { code = "exam_locked", message = ex.Message });
        }
        catch (ExamBankMatchException ex)
        {
            return Conflict(new
            {
                code = "bank_match",
                message = ex.Message,
                bankMatch = new ExamBankMatchDto { QuizId = ex.QuizId, QuestionText = ex.QuestionText },
            });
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
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exams endpoint failed");
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    private static ExamSettingsInput ToInput(ExamUpsertRequest r) => new(
        r.ModuleId, r.Title, r.Instructions, r.AvailabilityMode, r.OpensAt, r.ClosesAt,
        r.TimeLimitMinutes, r.MaxAttempts, r.ShuffleQuestions, r.ShuffleOptions);

    private static ExamQuestionInput ToInput(ExamQuestionUpsertRequest r) => new(
        r.Type, r.Text, r.Points, r.Options, r.CorrectOptionIndex, r.ExpectedAnswer, r.AcknowledgeBankMatch);

    private static T Fill<T>(T dto, Exam e, int attempts, int submitted, string status) where T : ExamListItemDto
    {
        dto.Id = e.Id;
        dto.CourseId = e.CourseId;
        dto.ModuleId = e.ModuleId;
        dto.ModuleName = e.Module?.Name;
        dto.Title = e.Title;
        dto.IsVisible = e.IsVisible;
        dto.AvailabilityMode = e.AvailabilityMode;
        dto.IsOpen = e.IsOpen;
        dto.OpensAt = e.OpensAt;
        dto.ClosesAt = e.ClosesAt;
        dto.TimeLimitMinutes = e.TimeLimitMinutes;
        dto.MaxAttempts = e.MaxAttempts;
        dto.QuestionCount = e.Questions.Count;
        dto.TotalPoints = e.Questions.Sum(q => q.Points);
        dto.HasOpenQuestions = e.Questions.Any(q => q.Type == ExamRules.TypeOpen);
        dto.AttemptCount = attempts;
        dto.SubmittedCount = submitted;
        dto.Status = status;
        dto.Locked = attempts > 0;
        dto.CreatedAt = e.CreatedAt;
        dto.UpdatedAt = e.UpdatedAt;
        return dto;
    }

    private static ExamListItemDto MapList(Exam e, int attempts, int submitted, string status)
        => Fill(new ExamListItemDto(), e, attempts, submitted, status);

    private static ExamDetailDto MapDetail(ExamDetailResult d)
    {
        var dto = Fill(new ExamDetailDto(), d.Exam, d.Attempts, d.Submitted, d.Status);
        dto.Instructions = d.Exam.Instructions;
        dto.ShuffleQuestions = d.Exam.ShuffleQuestions;
        dto.ShuffleOptions = d.Exam.ShuffleOptions;
        dto.Questions = d.Exam.Questions.OrderBy(q => q.Position).Select(q => MapQuestion(q, d.BankMatchTexts)).ToList();
        return dto;
    }

    private static ExamQuestionDto MapQuestion(ExamQuestion q, Dictionary<int, string>? bankTexts)
        => new()
        {
            Id = q.Id,
            Position = q.Position,
            Type = q.Type,
            Text = q.Text,
            Points = q.Points,
            Options = q.OptionsJson == null ? null : JsonSerializer.Deserialize<List<string>>(q.OptionsJson),
            CorrectOptionIndex = q.CorrectOptionIndex,
            ExpectedAnswer = q.ExpectedAnswer,
            SourceQuizId = q.SourceQuizId,
            BankMatch = q.BankMatchQuizId == null
                ? null
                : new ExamBankMatchDto
                {
                    QuizId = q.BankMatchQuizId.Value,
                    QuestionText = bankTexts != null && bankTexts.TryGetValue(q.BankMatchQuizId.Value, out var t) ? t : "",
                },
        };
}
