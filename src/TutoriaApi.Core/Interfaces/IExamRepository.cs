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
    Task<Dictionary<int, (int Attempts, int Submitted)>> GetAttemptCountsAsync(IReadOnlyCollection<int> examIds);
    Task<bool> HasAttemptsAsync(int examId);
    Task<ExamQuestion> AddQuestionAsync(ExamQuestion question);
    Task AddQuestionsAsync(IEnumerable<ExamQuestion> questions);
    Task SaveChangesAsync();
    Task RemoveQuestionAsync(ExamQuestion question);
    Task<List<BankQuizRow>> GetBankQuizzesAsync(int courseId);
    Task<List<ExamAttempt>> GetAttemptsWithStudentAsync(int examId);
    Task<List<ExamIntegrityEvent>> GetIntegrityEventsAsync(IReadOnlyCollection<int> attemptIds);
    Task<Dictionary<int, string?>> GetMatriculasAsync(int universityId, IReadOnlyCollection<int> userIds);

    Task<List<ExamRosterRow>> GetRosterAsync(int courseId, int universityId);
    Task<List<StudentExamPin>> GetPinsAsync(int universityId, IReadOnlyCollection<int> userIds);
    Task UpsertPinsAsync(IEnumerable<StudentExamPin> pins);
    Task<StudentExamPin?> GetPinAsync(int universityId, int userId);
}
