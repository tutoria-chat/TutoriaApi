using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

/// <summary>The Provas module isn't contracted by the course's institution (403 exams_not_contracted).</summary>
public class ExamsNotContractedException : Exception
{
    public ExamsNotContractedException() : base("O módulo de Provas não está contratado para esta instituição.") { }
}

/// <summary>Students already took the exam: questions and attempt rules can't change (409 exam_locked).</summary>
public class ExamLockedException : Exception
{
    public ExamLockedException()
        : base("Já existem tentativas: as questões e as regras de tentativas não podem mais mudar.") { }
}

/// <summary>A similar practice-bank question exists and the professor hasn't acknowledged it (409 bank_match).</summary>
public class ExamBankMatchException : Exception
{
    public int QuizId { get; }
    public string QuestionText { get; }

    public ExamBankMatchException(int quizId, string questionText)
        : base("Esta questão está no banco de prática. Os alunos podem ter praticado com ela.")
    {
        QuizId = quizId;
        QuestionText = questionText;
    }
}

/// <summary>A review step can't happen in the attempt's current state (409 with a code).</summary>
public class ExamReviewException : Exception
{
    public string Code { get; }
    public int? Missing { get; }

    public ExamReviewException(string code, string message, int? missing = null) : base(message)
    {
        Code = code;
        Missing = missing;
    }
}

public record ExamSettingsInput(
    int? ModuleId, string Title, string? Instructions, string AvailabilityMode,
    DateTime? OpensAt, DateTime? ClosesAt, int? TimeLimitMinutes, int MaxAttempts,
    bool ShuffleQuestions, bool ShuffleOptions);

public record ExamQuestionInput(
    string Type, string Text, decimal Points, List<string>? Options, int? CorrectOptionIndex,
    string? ExpectedAnswer, bool AcknowledgeBankMatch);

public record ExamListEntry(Exam Exam, int Attempts, int Submitted, string Status, int Approved = 0, int Released = 0);

public record ExamDetailResult(Exam Exam, int Attempts, int Submitted, string Status, Dictionary<int, string> BankMatchTexts,
    int Approved = 0, int Released = 0);

public record ExamAttemptRow(ExamAttempt Attempt, string StudentName, string? Matricula, IntegritySummaryView Integrity, string EffectiveStatus);

/// <summary>Integrity counts + the "worth a look" flag (Core.Utilities.IntegritySummary + IsFlagged).</summary>
public record IntegritySummaryView(Utilities.IntegritySummary Summary, bool Flagged);

/// <summary>One question of an attempt under review, in the exam's order; Answer null = left blank (no row yet).</summary>
/// <summary>ReadRequired = read-first applies (open answer, MEC institution); ReadByMe = the current reviewer read it.</summary>
public record ExamReviewItem(ExamQuestion Question, ExamAnswer? Answer, bool ReadRequired = false, bool ReadByMe = false);

public record ExamAttemptReview(
    Exam Exam, ExamAttempt Attempt, string StudentName, string? Matricula, IntegritySummaryView Integrity,
    string EffectiveStatus, List<ExamIntegrityEvent> Events, List<ExamReviewItem> Items,
    string? ApprovedByName, string? ReleasedByName);

/// <summary>Review progress of one attempt (results table).</summary>
public record ExamReviewProgress(int Reviewed, int Total);

/// <summary>How often the professor kept or changed the assistant's suggested grade (bias/agreement monitoring).</summary>
public record ExamAssistantReportRow(int QuestionId, int Position, int Suggestions, int Accepted, int Changed,
    int Raised, int Lowered, decimal AvgAbsDifference);

public record ExamAssistantReport(int Suggestions, int Accepted, int Changed, int Raised, int Lowered,
    decimal AvgAbsDifference, List<ExamAssistantReportRow> Questions);

public record ExamAppealView(ExamGradeAppeal Appeal, string StudentName, string? Matricula, int? QuestionPosition);

public record ExamPinRosterEntry(int StudentId, string Name, string? Matricula, string? Email, bool HasPin, DateTime? IssuedAt, DateTime? LockedUntil);

public record ExamPinIssued(int StudentId, string Name, string? Matricula, string? Email, string Pin, bool Emailed);

public interface IExamService
{
    Task<List<ExamListEntry>> ListAsync(int courseId, User currentUser);
    Task<ExamDetailResult?> GetAsync(int id, User currentUser);
    Task<ExamDetailResult> CreateAsync(int courseId, ExamSettingsInput input, User currentUser);
    Task<ExamDetailResult> UpdateAsync(int id, ExamSettingsInput input, User currentUser);
    Task DeleteAsync(int id, User currentUser);
    Task<ExamDetailResult> SetVisibilityAsync(int id, bool isVisible, User currentUser);
    Task<ExamDetailResult> SetOpenAsync(int id, bool isOpen, User currentUser);

    Task<ExamQuestion> AddQuestionAsync(int examId, ExamQuestionInput input, User currentUser);
    Task<ExamQuestion> UpdateQuestionAsync(int examId, int questionId, ExamQuestionInput input, User currentUser);
    Task DeleteQuestionAsync(int examId, int questionId, User currentUser);
    Task<List<ExamQuestion>> ReorderQuestionsAsync(int examId, List<int> questionIds, User currentUser);
    Task<List<ExamQuestion>> ImportFromBankAsync(int examId, List<int> quizIds, decimal? points, bool acknowledgeBankMatch, User currentUser);

    Task<List<ExamAttemptRow>> GetAttemptsAsync(int examId, User currentUser);
    Task<Dictionary<int, ExamReviewProgress>> GetReviewProgressAsync(Exam exam, IReadOnlyCollection<ExamAttempt> attempts);

    // ---- human review (phase 2) ----
    Task<ExamAttemptReview> GetAttemptReviewAsync(int examId, int attemptId, User currentUser);
    Task<ExamReviewItem> ReviewAnswerAsync(int examId, int attemptId, int questionId, decimal? points, string? comment,
        bool reviewed, User currentUser, bool answerRead = false);
    Task<ExamAssistantReport> GetAssistantReportAsync(int examId, User currentUser);
    Task<List<ExamAppealView>> GetAppealsAsync(int examId, User currentUser);
    Task<ExamAppealView> RespondAppealAsync(int examId, int appealId, string response, User currentUser);

    // Phase 3: exports and sending released grades out (REST + LTI AGS)
    Task<ExamGradebook> GetGradebookAsync(int examId, User currentUser);
    /// <summary>format "csv" or "xlsx".</summary>
    Task<ExamExportFile> ExportAsync(int examId, string format, User currentUser);
    Task<GradeDeliveryOverview> GetGradeDeliveriesAsync(int examId, User currentUser);
    Task<int> RetryGradeDeliveriesAsync(int examId, User currentUser);
    Task<Dictionary<int, int>> GetOpenAppealCountsAsync(IReadOnlyCollection<int> attemptIds);
    Task<ExamAttemptReview> ApproveAttemptAsync(int examId, int attemptId, string? comment, User currentUser);
    Task<ExamAttemptReview> ReopenAttemptAsync(int examId, int attemptId, User currentUser);
    Task<int> ReleaseAsync(int examId, List<int>? attemptIds, User currentUser);

    Task<List<ExamPinRosterEntry>> GetPinRosterAsync(int courseId, User currentUser);
    Task<List<ExamPinIssued>> GeneratePinsAsync(int courseId, List<int>? studentIds, bool regenerate, bool sendEmail, User currentUser);
    Task UnlockPinAsync(int courseId, int studentId, User currentUser);
}

public record ExamGradebookQuestion(int Id, int Position, string Type, decimal Points);

public record ExamGradebookRow(
    int StudentId, string Name, string? Matricula, int AttemptId, int AttemptNumber, string Status,
    string ReviewStatus, DateTime? SubmittedAt, decimal? Score, decimal MaxScore, decimal? Percent,
    DateTime? ReleasedAt, bool Flagged, Dictionary<int, decimal?> QuestionPoints);

/// <summary>One row per attempt. Score = the professor's confirmed grade (null until approved).</summary>
public record ExamGradebook(
    int ExamId, int UniversityId, string Title, string CourseName, string CourseCode, decimal MaxScore,
    List<ExamGradebookQuestion> Questions, List<ExamGradebookRow> Rows);

public record ExamExportFile(byte[] Content, string ContentType, string FileName);
