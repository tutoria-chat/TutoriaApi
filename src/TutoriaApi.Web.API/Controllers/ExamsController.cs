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
            return Ok(items.Select(e => MapList(e)).ToList());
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
            var progress = detail == null
                ? new Dictionary<int, ExamReviewProgress>()
                : await _exams.GetReviewProgressAsync(detail.Exam, rows.Select(r => r.Attempt).ToList());
            var appeals = await _exams.GetOpenAppealCountsAsync(rows.Select(r => r.Attempt.Id).ToList());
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
                ReviewStatus = r.Attempt.ReviewStatus,
                ReviewedCount = progress.GetValueOrDefault(r.Attempt.Id)?.Reviewed ?? 0,
                QuestionCount = progress.GetValueOrDefault(r.Attempt.Id)?.Total ?? 0,
                FinalScore = r.Attempt.FinalScore,
                MaxScore = r.Attempt.MaxScore,
                ApprovedAt = r.Attempt.ApprovedAt,
                ReleasedAt = r.Attempt.ReleasedAt,
                OpenAppeals = appeals.GetValueOrDefault(r.Attempt.Id),
            }).ToList());
        });

    // ---------------- human review (phase 2) ----------------

    [HttpGet("{id:int}/attempts/{attemptId:int}/review")]
    public Task<IActionResult> AttemptReview(int id, int attemptId)
        => Run(async user => Ok(MapReview(await _exams.GetAttemptReviewAsync(id, attemptId, user))));

    [HttpPut("{id:int}/attempts/{attemptId:int}/questions/{questionId:int}/review")]
    public Task<IActionResult> ReviewAnswer(int id, int attemptId, int questionId, [FromBody] ExamAnswerReviewRequest request)
        => Run(async user =>
        {
            var item = await _exams.ReviewAnswerAsync(id, attemptId, questionId, request.Points, request.Comment,
                request.Reviewed, user, request.AnswerRead);
            return Ok(MapReviewQuestion(item));
        });

    [HttpPost("{id:int}/attempts/{attemptId:int}/approve")]
    public Task<IActionResult> Approve(int id, int attemptId, [FromBody] ExamApproveRequest? request)
        => Run(async user => Ok(MapReview(await _exams.ApproveAttemptAsync(id, attemptId, request?.Comment, user))));

    [HttpPost("{id:int}/attempts/{attemptId:int}/reopen")]
    public Task<IActionResult> Reopen(int id, int attemptId)
        => Run(async user => Ok(MapReview(await _exams.ReopenAttemptAsync(id, attemptId, user))));

    /// <summary>How often professors kept or changed the assistant's suggested grade (bias/agreement monitoring).</summary>
    [HttpGet("{id:int}/assistant-report")]
    public Task<IActionResult> AssistantReport(int id)
        => Run(async user =>
        {
            var r = await _exams.GetAssistantReportAsync(id, user);
            return Ok(new ExamAssistantReportDto
            {
                Suggestions = r.Suggestions, Accepted = r.Accepted, Changed = r.Changed,
                Raised = r.Raised, Lowered = r.Lowered, AvgAbsDifference = r.AvgAbsDifference,
                Questions = r.Questions.Select(q => new ExamAssistantReportRowDto
                {
                    QuestionId = q.QuestionId, Position = q.Position, Suggestions = q.Suggestions,
                    Accepted = q.Accepted, Changed = q.Changed, Raised = q.Raised, Lowered = q.Lowered,
                    AvgAbsDifference = q.AvgAbsDifference,
                }).ToList(),
            });
        });

    [HttpGet("{id:int}/appeals")]
    public Task<IActionResult> Appeals(int id)
        => Run(async user => Ok((await _exams.GetAppealsAsync(id, user)).Select(MapAppeal).ToList()));

    [HttpPost("{id:int}/appeals/{appealId:int}/respond")]
    public Task<IActionResult> RespondAppeal(int id, int appealId, [FromBody] ExamAppealRespondRequest request)
        => Run(async user => Ok(MapAppeal(await _exams.RespondAppealAsync(id, appealId, request.Response, user))));

    [HttpPost("{id:int}/release")]
    public Task<IActionResult> Release(int id, [FromBody] ExamReleaseRequest? request)
        => Run(async user => Ok(new ExamReleaseResponse
        {
            Released = await _exams.ReleaseAsync(id, request?.AttemptIds, user),
        }));

    // ---------------- phase 3: exports + grade deliveries ----------------

    /// <summary>One row per attempt with per-question points; the dashboard builds the PDF from it.</summary>
    [HttpGet("{id:int}/gradebook")]
    public Task<IActionResult> Gradebook(int id)
        => Run(async user => Ok(await _exams.GetGradebookAsync(id, user)));

    /// <summary>Grade export as a file: format=csv (Excel in Portuguese) or xlsx.</summary>
    [HttpGet("{id:int}/export")]
    public Task<IActionResult> Export(int id, [FromQuery] string format = "xlsx")
        => Run(async user =>
        {
            var file = await _exams.ExportAsync(id, format, user);
            return File(file.Content, file.ContentType, file.FileName);
        });

    /// <summary>Sends of released grades to the institution's system (REST) and the LMS gradebook (LTI).</summary>
    [HttpGet("{id:int}/grade-deliveries")]
    public Task<IActionResult> GradeDeliveries(int id)
        => Run(async user => Ok(await _exams.GetGradeDeliveriesAsync(id, user)));

    [HttpPost("{id:int}/grade-deliveries/retry")]
    public Task<IActionResult> RetryGradeDeliveries(int id)
        => Run(async user => Ok(new { requeued = await _exams.RetryGradeDeliveriesAsync(id, user) }));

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
        catch (ExamReviewException ex)
        {
            return Conflict(new { code = ex.Code, message = ex.Message, missing = ex.Missing });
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

    private static T Fill<T>(T dto, Exam e, int attempts, int submitted, string status, int approved, int released)
        where T : ExamListItemDto
    {
        dto.ApprovedCount = approved;
        dto.ReleasedCount = released;
        dto.CanSendToBank = status != ExamRules.StatusOpen && approved > 0;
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

    private static ExamListItemDto MapList(ExamListEntry e)
        => Fill(new ExamListItemDto(), e.Exam, e.Attempts, e.Submitted, e.Status, e.Approved, e.Released);

    private static ExamDetailDto MapDetail(ExamDetailResult d)
    {
        var dto = Fill(new ExamDetailDto(), d.Exam, d.Attempts, d.Submitted, d.Status, d.Approved, d.Released);
        dto.Instructions = d.Exam.Instructions;
        dto.ShuffleQuestions = d.Exam.ShuffleQuestions;
        dto.ShuffleOptions = d.Exam.ShuffleOptions;
        dto.AssistantMode = ExamRules.AssistantMode(d.Exam.Course?.University);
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
            SentToBankQuizId = q.SentToBankQuizId,
            SentToBankAt = q.SentToBankAt,
            BankMatch = q.BankMatchQuizId == null
                ? null
                : new ExamBankMatchDto
                {
                    QuizId = q.BankMatchQuizId.Value,
                    QuestionText = bankTexts != null && bankTexts.TryGetValue(q.BankMatchQuizId.Value, out var t) ? t : "",
                },
        };

    private static ExamAttemptReviewDto MapReview(ExamAttemptReview r)
    {
        var a = r.Attempt;
        var questions = r.Items.Select(MapReviewQuestion).ToList();
        var position = 1;
        foreach (var q in questions) q.Position = position++;
        var s = r.Integrity.Summary;
        return new ExamAttemptReviewDto
        {
            Id = a.Id,
            ExamId = r.Exam.Id,
            ExamTitle = r.Exam.Title,
            StudentId = a.StudentId,
            StudentName = r.StudentName,
            Matricula = r.Matricula,
            AttemptNumber = a.AttemptNumber,
            Status = r.EffectiveStatus,
            StartedAt = a.StartedAt,
            SubmittedAt = a.SubmittedAt,
            DeadlineAt = a.DeadlineAt,
            AutoScore = a.AutoScore,
            AutoMaxScore = a.AutoMaxScore,
            ReviewStatus = a.ReviewStatus,
            FinalScore = a.FinalScore,
            MaxScore = a.MaxScore ?? questions.Sum(q => q.Points),
            ReviewerComment = a.ReviewerComment,
            ApprovedAt = a.ApprovedAt,
            ApprovedByName = r.ApprovedByName,
            ReleasedAt = a.ReleasedAt,
            ReleasedByName = r.ReleasedByName,
            ReviewedCount = questions.Count(q => q.Answer.ReviewedAt != null && q.Answer.ReviewedPoints != null),
            QuestionCount = questions.Count,
            CurrentScore = questions.Sum(q => q.Answer.ReviewedPoints ?? 0),
            Integrity = new ExamIntegrityDto
            {
                LeftPage = s.LeftPage,
                LeftPageSeconds = s.LeftPageSeconds,
                Paste = s.Paste,
                PastedChars = s.PastedChars,
                CopyBlocked = s.CopyBlocked,
                KeylessInput = s.KeylessInput,
                FullscreenExit = s.FullscreenExit,
                AiExtension = s.AiExtension,
                ConcurrentSession = s.ConcurrentSession,
                Resumed = s.Resumed,
            },
            Flagged = r.Integrity.Flagged,
            Events = r.Events.Select(e => new ExamIntegrityEventDto
            {
                Type = e.Type,
                QuestionId = e.QuestionId,
                Chars = e.Chars,
                DurationMs = e.DurationMs,
                Detail = e.Detail,
                OccurredAt = e.OccurredAt,
            }).ToList(),
            Questions = questions,
        };
    }

    private static ExamAppealDto MapAppeal(ExamAppealView v) => new()
    {
        Id = v.Appeal.Id,
        AttemptId = v.Appeal.AttemptId,
        StudentId = v.Appeal.StudentId,
        StudentName = v.StudentName,
        Matricula = v.Matricula,
        QuestionId = v.Appeal.QuestionId,
        QuestionPosition = v.QuestionPosition,
        Message = v.Appeal.Message,
        Status = v.Appeal.Status,
        Response = v.Appeal.Response,
        CreatedAt = v.Appeal.CreatedAt,
        RespondedAt = v.Appeal.RespondedAt,
    };

    private static ExamReviewQuestionDto MapReviewQuestion(ExamReviewItem item)
    {
        var q = item.Question;
        var ans = item.Answer;
        bool? correct = null;
        decimal? auto = null;
        if (q.Type == ExamRules.TypeMultipleChoice)
        {
            correct = ans?.SelectedOptionIndex != null && ans.SelectedOptionIndex == q.CorrectOptionIndex;
            auto = correct == true ? q.Points : 0m;
        }
        JsonElement? draft = null;
        if (!string.IsNullOrWhiteSpace(ans?.AiDraftJson))
        {
            try
            {
                // Audit fields (model, who asked) stay in the database, never on staff screens.
                var node = System.Text.Json.Nodes.JsonNode.Parse(ans!.AiDraftJson!);
                if (node is System.Text.Json.Nodes.JsonObject obj)
                {
                    obj.Remove("model");
                    obj.Remove("requested_by_user_id");
                }
                draft = JsonSerializer.SerializeToElement(node);
            }
            catch (JsonException) { }
        }
        var hasAnswer = ans != null && (ans.SelectedOptionIndex != null || !string.IsNullOrWhiteSpace(ans.TextAnswer));
        // MEC institution: nothing from the assistant reaches this reviewer before they read the
        // whole answer themselves (CNE/CP 1/2026 Art. 40 §4).
        var hideAssistant = item.ReadRequired && !item.ReadByMe;
        return new ExamReviewQuestionDto
        {
            QuestionId = q.Id,
            Position = q.Position,
            Type = q.Type,
            Text = q.Text,
            Points = q.Points,
            Options = q.OptionsJson == null ? null : JsonSerializer.Deserialize<List<string>>(q.OptionsJson),
            CorrectOptionIndex = q.CorrectOptionIndex,
            ExpectedAnswer = q.ExpectedAnswer,
            Answer = new ExamAnswerReviewDto
            {
                AnswerId = ans?.Id,
                SelectedOptionIndex = ans?.SelectedOptionIndex,
                TextAnswer = ans?.TextAnswer,
                AnsweredAt = hasAnswer ? ans!.AnsweredAt : null,
                IsCorrect = correct,
                AutoPoints = auto,
                ReviewedPoints = ans?.ReviewedPoints,
                ReviewerComment = ans?.ReviewerComment,
                ReviewedAt = ans?.ReviewedAt,
                AiDraft = hideAssistant ? null : draft,
                AiDraftAt = ans?.AiDraftAt,
                AiDraftCount = ans?.AiDraftCount ?? 0,
                AiDraftsLeft = Math.Max(0, ExamRules.MaxAiDraftsPerAnswer - (ans?.AiDraftCount ?? 0)),
                AnswerReadAt = ans?.AnswerReadAt,
                SuggestedPoints = hideAssistant ? null : ans?.SuggestedPoints,
                SuggestionDecision = ans?.SuggestionDecision,
                ReadRequired = item.ReadRequired,
                ReadByMe = item.ReadByMe,
            },
        };
    }
}
