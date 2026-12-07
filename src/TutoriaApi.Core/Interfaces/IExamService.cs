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

public record ExamSettingsInput(
    int? ModuleId, string Title, string? Instructions, string AvailabilityMode,
    DateTime? OpensAt, DateTime? ClosesAt, int? TimeLimitMinutes, int MaxAttempts,
    bool ShuffleQuestions, bool ShuffleOptions);

public record ExamQuestionInput(
    string Type, string Text, decimal Points, List<string>? Options, int? CorrectOptionIndex,
    string? ExpectedAnswer, bool AcknowledgeBankMatch);

public record ExamListEntry(Exam Exam, int Attempts, int Submitted, string Status);

public record ExamDetailResult(Exam Exam, int Attempts, int Submitted, string Status, Dictionary<int, string> BankMatchTexts);

public record ExamAttemptRow(ExamAttempt Attempt, string StudentName, string? Matricula, IntegritySummaryView Integrity, string EffectiveStatus);

/// <summary>Integrity counts + the "worth a look" flag (Core.Utilities.IntegritySummary + IsFlagged).</summary>
public record IntegritySummaryView(Utilities.IntegritySummary Summary, bool Flagged);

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

    Task<List<ExamPinRosterEntry>> GetPinRosterAsync(int courseId, User currentUser);
    Task<List<ExamPinIssued>> GeneratePinsAsync(int courseId, List<int>? studentIds, bool regenerate, bool sendEmail, User currentUser);
    Task UnlockPinAsync(int courseId, int studentId, User currentUser);
}
