using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

/// <summary>A practice-bank question (Python-owned "Quizzes" table, read with raw SQL).</summary>
public class BankQuizRow
{
    public int Id { get; set; }
    public string QuestionText { get; set; } = "";
    public string OptionA { get; set; } = "";
    public string OptionB { get; set; } = "";
    public string OptionC { get; set; } = "";
    public string OptionD { get; set; } = "";
    public string? OptionE { get; set; }
    public string CorrectAnswer { get; set; } = "A";
}

/// <summary>Attempt counts of an exam (default = all zero).</summary>
public readonly record struct ExamAttemptCounts(int Attempts, int Submitted, int Approved = 0, int Released = 0);

/// <summary>A student of a course with what the PIN screen needs.</summary>
public class ExamRosterRow
{
    public int StudentId { get; set; }
    public string Name { get; set; } = "";
    public string? Matricula { get; set; }
    public string? Email { get; set; }
    public string LanguagePreference { get; set; } = "pt-br";
}

public interface IExamRepository : IRepository<Exam>
{
    Task<List<Exam>> GetByCourseAsync(int courseId);
    /// <summary>Exam (not deleted) with Course.University, Module and Questions.</summary>
    Task<Exam?> GetDetailAsync(int id);
    Task<Dictionary<int, ExamAttemptCounts>> GetAttemptCountsAsync(IReadOnlyCollection<int> examIds);
    Task<bool> HasAttemptsAsync(int examId);
    Task<ExamQuestion> AddQuestionAsync(ExamQuestion question);
    Task AddQuestionsAsync(IEnumerable<ExamQuestion> questions);
    Task SaveChangesAsync();
    Task RemoveQuestionAsync(ExamQuestion question);
    Task<List<BankQuizRow>> GetBankQuizzesAsync(int courseId);
    Task<List<ExamAttempt>> GetAttemptsWithStudentAsync(int examId);
    Task<List<ExamIntegrityEvent>> GetIntegrityEventsAsync(IReadOnlyCollection<int> attemptIds);
    /// <summary>Attempt of the exam with Student and Answers (tracked).</summary>
    Task<ExamAttempt?> GetAttemptForReviewAsync(int examId, int attemptId);
    /// <summary>Per attempt: how many answers the professor checked.</summary>
    Task<Dictionary<int, int>> GetReviewedCountsAsync(IReadOnlyCollection<int> attemptIds);
    Task<Dictionary<int, string>> GetUserNamesAsync(IReadOnlyCollection<int> userIds);
    void AddAnswer(ExamAnswer answer);
    /// <summary>Every answer of the exam's attempts (assistant agreement report).</summary>
    Task<List<ExamAnswer>> GetAnswersOfExamAsync(int examId);
    /// <summary>Appeals of the exam's attempts, with Attempt.Student.</summary>
    Task<List<ExamGradeAppeal>> GetAppealsAsync(int examId);
    Task<ExamGradeAppeal?> GetAppealAsync(int examId, int appealId);
    Task<Dictionary<int, int>> GetOpenAppealCountsAsync(IReadOnlyCollection<int> attemptIds);
    Task<Dictionary<int, string?>> GetMatriculasAsync(int universityId, IReadOnlyCollection<int> userIds);

    Task<List<ExamRosterRow>> GetRosterAsync(int courseId, int universityId);
    Task<List<StudentExamPin>> GetPinsAsync(int universityId, IReadOnlyCollection<int> userIds);
    Task UpsertPinsAsync(IEnumerable<StudentExamPin> pins);
    Task<StudentExamPin?> GetPinAsync(int universityId, int userId);
}
