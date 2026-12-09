using System.Text.Json;
using System.ComponentModel.DataAnnotations;

namespace TutoriaApi.Web.API.DTOs;

public class ExamListItemDto
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public int? ModuleId { get; set; }
    public string? ModuleName { get; set; }
    public string Title { get; set; } = "";
    public bool IsVisible { get; set; }
    public string AvailabilityMode { get; set; } = "schedule";
    public bool IsOpen { get; set; }
    public DateTime? OpensAt { get; set; }
    public DateTime? ClosesAt { get; set; }
    public int? TimeLimitMinutes { get; set; }
    public int MaxAttempts { get; set; }
    public int QuestionCount { get; set; }
    public decimal TotalPoints { get; set; }
    public bool HasOpenQuestions { get; set; }
    public int AttemptCount { get; set; }
    public int SubmittedCount { get; set; }
    public string Status { get; set; } = "hidden";
    public bool Locked { get; set; }
    /// <summary>Attempts whose correction the professor confirmed / whose grade the student sees.</summary>
    public int ApprovedCount { get; set; }
    public int ReleasedCount { get; set; }
    /// <summary>Closed questions may go to the practice bank: the exam isn't open and something was graded.</summary>
    public bool CanSendToBank { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class ExamDetailDto : ExamListItemDto
{
    public string? Instructions { get; set; }
    public bool ShuffleQuestions { get; set; }
    public bool ShuffleOptions { get; set; }
    /// <summary>"feedback", "score" (corporate) or "guarded_score" (MEC institution: read first, suggestion only).</summary>
    public string AssistantMode { get; set; } = "feedback";
    public List<ExamQuestionDto> Questions { get; set; } = new();
}

public class ExamBankMatchDto
{
    public int QuizId { get; set; }
    public string QuestionText { get; set; } = "";
}

public class ExamQuestionDto
{
    public int Id { get; set; }
    public int Position { get; set; }
    public string Type { get; set; } = "";
    public string Text { get; set; } = "";
    public decimal Points { get; set; }
    public List<string>? Options { get; set; }
    public int? CorrectOptionIndex { get; set; }
    public string? ExpectedAnswer { get; set; }
    public int? SourceQuizId { get; set; }
    public ExamBankMatchDto? BankMatch { get; set; }
    public int? SentToBankQuizId { get; set; }
    public DateTime? SentToBankAt { get; set; }
}

public class ExamUpsertRequest
{
    public int CourseId { get; set; }
    public int? ModuleId { get; set; }
    [Required, MaxLength(200)] public string Title { get; set; } = "";
    public string? Instructions { get; set; }
    [Required] public string AvailabilityMode { get; set; } = "schedule";
    public DateTime? OpensAt { get; set; }
    public DateTime? ClosesAt { get; set; }
    public int? TimeLimitMinutes { get; set; }
    public int MaxAttempts { get; set; } = 1;
    public bool ShuffleQuestions { get; set; }
    public bool ShuffleOptions { get; set; }
}

public class ExamVisibilityRequest
{
    public bool IsVisible { get; set; }
}

public class ExamOpenRequest
{
    public bool IsOpen { get; set; }
}

public class ExamQuestionUpsertRequest
{
    [Required] public string Type { get; set; } = "";
    [Required] public string Text { get; set; } = "";
    public decimal Points { get; set; } = 1;
    public List<string>? Options { get; set; }
    public int? CorrectOptionIndex { get; set; }
    public string? ExpectedAnswer { get; set; }
    public bool AcknowledgeBankMatch { get; set; }
}

public class ExamQuestionOrderRequest
{
    [Required] public List<int> QuestionIds { get; set; } = new();
}

public class ExamImportRequest
{
    [Required] public List<int> QuizIds { get; set; } = new();
    public decimal? Points { get; set; }
    public bool AcknowledgeBankMatch { get; set; }
}

public class ExamIntegrityDto
{
    public int LeftPage { get; set; }
    public int LeftPageSeconds { get; set; }
    public int Paste { get; set; }
    public int PastedChars { get; set; }
    public int CopyBlocked { get; set; }
    public int KeylessInput { get; set; }
    public int FullscreenExit { get; set; }
    public int AiExtension { get; set; }
    public int ConcurrentSession { get; set; }
    public int Resumed { get; set; }
}

public class ExamAttemptSummaryDto
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public string StudentName { get; set; } = "";
    public string? Matricula { get; set; }
    public int AttemptNumber { get; set; }
    public string Status { get; set; } = "";
    public DateTime StartedAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? DeadlineAt { get; set; }
    public decimal? AutoScore { get; set; }
    public decimal? AutoMaxScore { get; set; }
    public bool HasOpenQuestions { get; set; }
    public ExamIntegrityDto Integrity { get; set; } = new();
    public bool Flagged { get; set; }
    /// <summary>"pending" or "approved".</summary>
    public string ReviewStatus { get; set; } = "pending";
    public int ReviewedCount { get; set; }
    public int QuestionCount { get; set; }
    public decimal? FinalScore { get; set; }
    public decimal? MaxScore { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public DateTime? ReleasedAt { get; set; }
    public int OpenAppeals { get; set; }
}

public class ExamIntegrityEventDto
{
    public string Type { get; set; } = "";
    public int? QuestionId { get; set; }
    public int? Chars { get; set; }
    public int? DurationMs { get; set; }
    public string? Detail { get; set; }
    public DateTime OccurredAt { get; set; }
}

/// <summary>The student's answer and the professor's review of one question (fields null when left blank).</summary>
public class ExamAnswerReviewDto
{
    public int? AnswerId { get; set; }
    public int? SelectedOptionIndex { get; set; }
    public string? TextAnswer { get; set; }
    public DateTime? AnsweredAt { get; set; }
    /// <summary>Multiple choice: the answer matches the key (computed, not a grade).</summary>
    public bool? IsCorrect { get; set; }
    /// <summary>Multiple choice: points the key gives; the professor confirms or changes them.</summary>
    public decimal? AutoPoints { get; set; }
    public decimal? ReviewedPoints { get; set; }
    public string? ReviewerComment { get; set; }
    public DateTime? ReviewedAt { get; set; }
    /// <summary>Assistant help for open answers (JSON written by tutoria-api), a suggestion only.</summary>
    public JsonElement? AiDraft { get; set; }
    public DateTime? AiDraftAt { get; set; }
    public int AiDraftCount { get; set; }
    public int AiDraftsLeft { get; set; }
    /// <summary>Guarded score: when the professor confirmed reading the whole answer.</summary>
    public DateTime? AnswerReadAt { get; set; }
    public decimal? SuggestedPoints { get; set; }
    /// <summary>"accepted" or "changed" once ticked, when there was a suggestion.</summary>
    public string? SuggestionDecision { get; set; }
    /// <summary>Open answer at a MEC institution: read whole before the assistant or "Conferida".</summary>
    public bool ReadRequired { get; set; }
    /// <summary>The current reviewer marked this answer read (aiDraft/suggestedPoints are null until then when ReadRequired).</summary>
    public bool ReadByMe { get; set; }
}

public class ExamReviewQuestionDto
{
    public int QuestionId { get; set; }
    public int Position { get; set; }
    public string Type { get; set; } = "";
    public string Text { get; set; } = "";
    public decimal Points { get; set; }
    public List<string>? Options { get; set; }
    public int? CorrectOptionIndex { get; set; }
    public string? ExpectedAnswer { get; set; }
    public ExamAnswerReviewDto Answer { get; set; } = new();
}

public class ExamAttemptReviewDto
{
    public int Id { get; set; }
    public int ExamId { get; set; }
    public string ExamTitle { get; set; } = "";
    public int StudentId { get; set; }
    public string StudentName { get; set; } = "";
    public string? Matricula { get; set; }
    public int AttemptNumber { get; set; }
    public string Status { get; set; } = "";
    public DateTime StartedAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? DeadlineAt { get; set; }
    public decimal? AutoScore { get; set; }
    public decimal? AutoMaxScore { get; set; }
    public string ReviewStatus { get; set; } = "pending";
    public decimal? FinalScore { get; set; }
    public decimal? MaxScore { get; set; }
    public string? ReviewerComment { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? ApprovedByName { get; set; }
    public DateTime? ReleasedAt { get; set; }
    public string? ReleasedByName { get; set; }
    public int ReviewedCount { get; set; }
    public int QuestionCount { get; set; }
    /// <summary>Sum of the points given so far (reviewed or not).</summary>
    public decimal CurrentScore { get; set; }
    public ExamIntegrityDto Integrity { get; set; } = new();
    public bool Flagged { get; set; }
    public List<ExamIntegrityEventDto> Events { get; set; } = new();
    public List<ExamReviewQuestionDto> Questions { get; set; } = new();
}

public class ExamAnswerReviewRequest
{
    public decimal? Points { get; set; }
    [MaxLength(4000)] public string? Comment { get; set; }
    /// <summary>True = "Conferida" (requires points); false = unchecked.</summary>
    public bool Reviewed { get; set; }
    /// <summary>True = "Li a resposta inteira" (guarded score; recorded once).</summary>
    public bool AnswerRead { get; set; }
}

public class ExamAssistantReportRowDto
{
    public int QuestionId { get; set; }
    public int Position { get; set; }
    public int Suggestions { get; set; }
    public int Accepted { get; set; }
    public int Changed { get; set; }
    public int Raised { get; set; }
    public int Lowered { get; set; }
    public decimal AvgAbsDifference { get; set; }
}

public class ExamAssistantReportDto
{
    public int Suggestions { get; set; }
    public int Accepted { get; set; }
    public int Changed { get; set; }
    public int Raised { get; set; }
    public int Lowered { get; set; }
    public decimal AvgAbsDifference { get; set; }
    public List<ExamAssistantReportRowDto> Questions { get; set; } = new();
}

public class ExamAppealDto
{
    public int Id { get; set; }
    public int AttemptId { get; set; }
    public int StudentId { get; set; }
    public string StudentName { get; set; } = "";
    public string? Matricula { get; set; }
    public int? QuestionId { get; set; }
    public int? QuestionPosition { get; set; }
    public string Message { get; set; } = "";
    public string Status { get; set; } = "open";
    public string? Response { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? RespondedAt { get; set; }
}

public class ExamAppealRespondRequest
{
    [Required, MaxLength(4000)] public string Response { get; set; } = "";
}

public class ExamApproveRequest
{
    [MaxLength(4000)] public string? Comment { get; set; }
}

public class ExamReleaseRequest
{
    /// <summary>Null = every confirmed correction not yet released.</summary>
    public List<int>? AttemptIds { get; set; }
}

public class ExamReleaseResponse
{
    public int Released { get; set; }
}

public class ExamPinRosterDto
{
    public int StudentId { get; set; }
    public string Name { get; set; } = "";
    public string? Matricula { get; set; }
    public string? Email { get; set; }
    public bool HasPin { get; set; }
    public DateTime? IssuedAt { get; set; }
    public DateTime? LockedUntil { get; set; }
}

public class ExamPinGenerateRequest
{
    public int CourseId { get; set; }
    public List<int>? StudentIds { get; set; }
    public bool Regenerate { get; set; }
    public bool SendEmail { get; set; }
}

public class ExamPinIssuedDto
{
    public int StudentId { get; set; }
    public string Name { get; set; } = "";
    public string? Matricula { get; set; }
    public string? Email { get; set; }
    public string Pin { get; set; } = "";
    public bool Emailed { get; set; }
}
