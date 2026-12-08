namespace TutoriaApi.Core.Entities;

/// <summary>
/// A graded exam ("Prova") of a course: the Provas module, separate from the practice quiz bank.
/// Students take it in the widget (tutoria-api serves them), with integrity signals always on.
/// Status rules live in <see cref="Utilities.ExamRules"/> and are mirrored by tutoria-api.
/// </summary>
public class Exam : BaseEntity
{
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;
    /// <summary>NULL = shown in every module widget of the course; set = only in that module.</summary>
    public int? ModuleId { get; set; }
    public Module? Module { get; set; }
    public required string Title { get; set; }
    public string? Instructions { get; set; }
    /// <summary>False = students don't see it at all (also acts as draft).</summary>
    public bool IsVisible { get; set; }
    /// <summary>"schedule" (opens/closes by itself) or "manual" (the professor opens and closes).</summary>
    public string AvailabilityMode { get; set; } = Utilities.ExamRules.ModeSchedule;
    public bool IsOpen { get; set; }
    /// <summary>Manual mode: set when the professor closes an exam that was open (status "closed", not "upcoming").</summary>
    public DateTime? ClosedAt { get; set; }
    public DateTime? OpensAt { get; set; }
    public DateTime? ClosesAt { get; set; }
    public int? TimeLimitMinutes { get; set; }
    public int MaxAttempts { get; set; } = 1;
    public bool ShuffleQuestions { get; set; }
    public bool ShuffleOptions { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime? DeletedAt { get; set; }
    public List<ExamQuestion> Questions { get; set; } = new();
}

public class ExamQuestion : BaseEntity
{
    public int ExamId { get; set; }
    public Exam Exam { get; set; } = null!;
    public int Position { get; set; }
    /// <summary>"multiple_choice" or "open".</summary>
    public required string Type { get; set; }
    public required string Text { get; set; }
    public decimal Points { get; set; }
    /// <summary>JSON array of 2–6 option texts (multiple choice only).</summary>
    public string? OptionsJson { get; set; }
    /// <summary>0-based index into OptionsJson (multiple choice only).</summary>
    public int? CorrectOptionIndex { get; set; }
    /// <summary>Open questions: what a good answer contains, for the reviewer (and the AI in phase 2).</summary>
    public string? ExpectedAnswer { get; set; }
    /// <summary>Practice-bank question this one was imported from.</summary>
    public int? SourceQuizId { get; set; }
    /// <summary>Similar practice-bank question found when added; the professor acknowledged the warning.</summary>
    public int? BankMatchQuizId { get; set; }
    /// <summary>Practice-bank question created from this one after grading (tutoria-api send-to-bank).</summary>
    public int? SentToBankQuizId { get; set; }
    public DateTime? SentToBankAt { get; set; }
}

/// <summary>Per-student exam PIN (BCrypt hash of 6 digits), one per student per university.</summary>
public class StudentExamPin : BaseEntity
{
    public int UserId { get; set; }
    public int UniversityId { get; set; }
    public required string PinHash { get; set; }
    public DateTime IssuedAt { get; set; }
    public int? IssuedByUserId { get; set; }
    public int FailedAttempts { get; set; }
    public DateTime? LockedUntil { get; set; }
    public DateTime? LastUsedAt { get; set; }
}

/// <summary>Written by tutoria-api (students); read here for the professor's results.</summary>
public class ExamAttempt : BaseEntity
{
    public int ExamId { get; set; }
    public Exam Exam { get; set; } = null!;
    public int StudentId { get; set; }
    public User Student { get; set; } = null!;
    public int? ModuleId { get; set; }
    public int AttemptNumber { get; set; }
    /// <summary>"in_progress", "submitted" or "expired" (finalized at the deadline).</summary>
    public string Status { get; set; } = Utilities.ExamRules.AttemptInProgress;
    public DateTime StartedAt { get; set; }
    public DateTime? DeadlineAt { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public string QuestionOrderJson { get; set; } = "[]";
    public string? OptionOrderJson { get; set; }
    public decimal? AutoScore { get; set; }
    public decimal? AutoMaxScore { get; set; }
    public string SessionNonce { get; set; } = "";
    public string? ClientInfo { get; set; }
    public DateTime? LastSeenAt { get; set; }

    // ---- human review (phase 2) ----
    /// <summary>"pending" or "approved" (the professor confirmed the correction after checking every answer).</summary>
    public string ReviewStatus { get; set; } = Utilities.ExamRules.ReviewPending;
    /// <summary>Sum of the reviewed points, set when approved.</summary>
    public decimal? FinalScore { get; set; }
    public decimal? MaxScore { get; set; }
    /// <summary>General comment for the student, shown with the released grade.</summary>
    public string? ReviewerComment { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public int? ApprovedByUserId { get; set; }
    /// <summary>Set = the student sees the grade in the widget.</summary>
    public DateTime? ReleasedAt { get; set; }
    public int? ReleasedByUserId { get; set; }
    public List<ExamAnswer> Answers { get; set; } = new();
}

public class ExamAnswer : BaseEntity
{
    public int AttemptId { get; set; }
    public ExamAttempt Attempt { get; set; } = null!;
    public int QuestionId { get; set; }
    public int? SelectedOptionIndex { get; set; }
    public string? TextAnswer { get; set; }
    public DateTime AnsweredAt { get; set; }
    public bool? IsCorrect { get; set; }
    public decimal? AutoPoints { get; set; }

    // ---- human review (phase 2) ----
    /// <summary>Points the professor gave (the grade). Null until reviewed.</summary>
    public decimal? ReviewedPoints { get; set; }
    /// <summary>Comment for the student on this answer.</summary>
    public string? ReviewerComment { get; set; }
    /// <summary>Set = the professor checked this answer ("Conferida").</summary>
    public DateTime? ReviewedAt { get; set; }
    public int? ReviewedByUserId { get; set; }
    /// <summary>Assistant help for open answers (tutoria-api): JSON, a suggestion only, never the grade.</summary>
    public string? AiDraftJson { get; set; }
    public DateTime? AiDraftAt { get; set; }
    public int AiDraftCount { get; set; }

    // ---- guarded score (MEC institution in score mode) ----
    /// <summary>The professor confirmed reading the whole answer ("Li a resposta inteira"); required
    /// before the assistant's suggestion is shown and before ticking an open answer.</summary>
    public DateTime? AnswerReadAt { get; set; }
    public int? AnswerReadByUserId { get; set; }
    /// <summary>Grade the assistant suggested (snapshot written by tutoria-api with the draft).</summary>
    public decimal? SuggestedPoints { get; set; }
    /// <summary>"accepted" (final = suggestion) or "changed", set when the professor ticks; audit + bias monitoring.</summary>
    public string? SuggestionDecision { get; set; }
}

/// <summary>A student's contestation of a released correction (high-risk safeguard: channel to contest).</summary>
public class ExamGradeAppeal
{
    public int Id { get; set; }
    public int AttemptId { get; set; }
    public ExamAttempt Attempt { get; set; } = null!;
    public int StudentId { get; set; }
    /// <summary>Null = about the whole correction.</summary>
    public int? QuestionId { get; set; }
    public required string Message { get; set; }
    /// <summary>"open" or "answered".</summary>
    public string Status { get; set; } = Utilities.ExamRules.AppealOpen;
    public string? Response { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? RespondedAt { get; set; }
    public int? RespondedByUserId { get; set; }
}

/// <summary>An integrity signal during an attempt. Signals, never verdicts.</summary>
public class ExamIntegrityEvent
{
    public long Id { get; set; }
    public int AttemptId { get; set; }
    public required string Type { get; set; }
    public int? QuestionId { get; set; }
    public int? Chars { get; set; }
    public int? DurationMs { get; set; }
    public string? Detail { get; set; }
    public DateTime OccurredAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
