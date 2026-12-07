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
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class ExamDetailDto : ExamListItemDto
{
    public string? Instructions { get; set; }
    public bool ShuffleQuestions { get; set; }
    public bool ShuffleOptions { get; set; }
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
