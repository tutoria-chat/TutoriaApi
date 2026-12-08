using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Infrastructure.Repositories;

public class ExamRepository : Repository<Exam>, IExamRepository
{
    public ExamRepository(TutoriaDbContext context) : base(context)
    {
    }

    public async Task<List<Exam>> GetByCourseAsync(int courseId)
        => await _dbSet
            .Include(e => e.Module)
            .Include(e => e.Questions)
            .Where(e => e.CourseId == courseId && e.DeletedAt == null)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync();

    public async Task<Exam?> GetDetailAsync(int id)
        => await _dbSet
            .Include(e => e.Course).ThenInclude(c => c.University)
            .Include(e => e.Module)
            .Include(e => e.Questions)
            .FirstOrDefaultAsync(e => e.Id == id && e.DeletedAt == null);

    public async Task<Dictionary<int, ExamAttemptCounts>> GetAttemptCountsAsync(IReadOnlyCollection<int> examIds)
    {
        if (examIds.Count == 0) return new();
        var rows = await _context.ExamAttempts
            .Where(a => examIds.Contains(a.ExamId))
            .GroupBy(a => a.ExamId)
            .Select(g => new
            {
                ExamId = g.Key,
                Attempts = g.Count(),
                Submitted = g.Count(a => a.Status != "in_progress"),
                Approved = g.Count(a => a.ReviewStatus == "approved"),
                Released = g.Count(a => a.ReleasedAt != null),
            })
            .ToListAsync();
        return rows.ToDictionary(r => r.ExamId, r => new ExamAttemptCounts(r.Attempts, r.Submitted, r.Approved, r.Released));
    }

    public Task<bool> HasAttemptsAsync(int examId)
        => _context.ExamAttempts.AnyAsync(a => a.ExamId == examId);

    public async Task<ExamQuestion> AddQuestionAsync(ExamQuestion question)
    {
        question.CreatedAt = DateTime.UtcNow;
        question.UpdatedAt = DateTime.UtcNow;
        _context.ExamQuestions.Add(question);
        await _context.SaveChangesAsync();
        return question;
    }

    public async Task AddQuestionsAsync(IEnumerable<ExamQuestion> questions)
    {
        var now = DateTime.UtcNow;
        foreach (var q in questions)
        {
            q.CreatedAt = now;
            q.UpdatedAt = now;
            _context.ExamQuestions.Add(q);
        }
        await _context.SaveChangesAsync();
    }

    public Task SaveChangesAsync() => _context.SaveChangesAsync();

    public async Task RemoveQuestionAsync(ExamQuestion question)
    {
        _context.ExamQuestions.Remove(question);
        await _context.SaveChangesAsync();
    }

    public async Task<List<BankQuizRow>> GetBankQuizzesAsync(int courseId)
        => await _context.Database.SqlQuery<BankQuizRow>($@"
                SELECT ""Id"", ""QuestionText"", ""OptionA"", ""OptionB"", ""OptionC"", ""OptionD"", ""OptionE"", ""CorrectAnswer""
                FROM ""Quizzes"" WHERE ""CourseId"" = {courseId}")
            .ToListAsync();

    public async Task<List<ExamAttempt>> GetAttemptsWithStudentAsync(int examId)
        => await _context.ExamAttempts
            .Include(a => a.Student)
            .Where(a => a.ExamId == examId)
            .OrderBy(a => a.Student.FirstName).ThenBy(a => a.Student.LastName).ThenBy(a => a.AttemptNumber)
            .ToListAsync();

    public async Task<List<ExamIntegrityEvent>> GetIntegrityEventsAsync(IReadOnlyCollection<int> attemptIds)
    {
        if (attemptIds.Count == 0) return new();
        return await _context.ExamIntegrityEvents.Where(e => attemptIds.Contains(e.AttemptId)).ToListAsync();
    }

    public Task<ExamAttempt?> GetAttemptForReviewAsync(int examId, int attemptId)
        => _context.ExamAttempts
            .Include(a => a.Student)
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.ExamId == examId);

    public async Task<Dictionary<int, int>> GetReviewedCountsAsync(IReadOnlyCollection<int> attemptIds)
    {
        if (attemptIds.Count == 0) return new();
        var rows = await _context.ExamAnswers
            .Where(a => attemptIds.Contains(a.AttemptId) && a.ReviewedAt != null)
            .GroupBy(a => a.AttemptId)
            .Select(g => new { AttemptId = g.Key, Count = g.Count() })
            .ToListAsync();
        return rows.ToDictionary(r => r.AttemptId, r => r.Count);
    }

    public async Task<Dictionary<int, string>> GetUserNamesAsync(IReadOnlyCollection<int> userIds)
    {
        if (userIds.Count == 0) return new();
        var rows = await _context.Users
            .Where(u => userIds.Contains(u.UserId))
            .Select(u => new { u.UserId, u.FirstName, u.LastName })
            .ToListAsync();
        return rows.ToDictionary(r => r.UserId, r => $"{r.FirstName} {r.LastName}".Trim());
    }

    public void AddAnswer(ExamAnswer answer) => _context.ExamAnswers.Add(answer);

    public async Task<List<ExamAnswer>> GetAnswersOfExamAsync(int examId)
        => await _context.ExamAnswers.AsNoTracking()
            .Where(a => _context.ExamAttempts.Any(t => t.Id == a.AttemptId && t.ExamId == examId))
            .ToListAsync();

    public async Task<List<ExamGradeAppeal>> GetAppealsAsync(int examId)
        => await _context.ExamGradeAppeals
            .Include(a => a.Attempt).ThenInclude(t => t.Student)
            .Where(a => a.Attempt.ExamId == examId)
            .OrderBy(a => a.Status == "answered").ThenByDescending(a => a.CreatedAt)
            .ToListAsync();

    public Task<ExamGradeAppeal?> GetAppealAsync(int examId, int appealId)
        => _context.ExamGradeAppeals
            .Include(a => a.Attempt).ThenInclude(t => t.Student)
            .FirstOrDefaultAsync(a => a.Id == appealId && a.Attempt.ExamId == examId);

    public async Task<Dictionary<int, int>> GetOpenAppealCountsAsync(IReadOnlyCollection<int> attemptIds)
    {
        if (attemptIds.Count == 0) return new();
        var rows = await _context.ExamGradeAppeals
            .Where(a => attemptIds.Contains(a.AttemptId) && a.Status == "open")
            .GroupBy(a => a.AttemptId)
            .Select(g => new { AttemptId = g.Key, Count = g.Count() })
            .ToListAsync();
        return rows.ToDictionary(r => r.AttemptId, r => r.Count);
    }

    public async Task<Dictionary<int, string?>> GetMatriculasAsync(int universityId, IReadOnlyCollection<int> userIds)
    {
        if (userIds.Count == 0) return new();
        var rows = await _context.UserUniversities
            .Where(uu => uu.UniversityId == universityId && userIds.Contains(uu.UserId))
            .Select(uu => new { uu.UserId, uu.ExternalId })
            .ToListAsync();
        var map = rows.GroupBy(r => r.UserId).ToDictionary(g => g.Key, g => g.First().ExternalId);
        // Legacy students keep the matrícula on Users.ExternalId.
        var missing = userIds.Where(id => !map.TryGetValue(id, out var m) || string.IsNullOrWhiteSpace(m)).ToList();
        if (missing.Count > 0)
        {
            var legacy = await _context.Users
                .Where(u => missing.Contains(u.UserId))
                .Select(u => new { u.UserId, u.ExternalId })
                .ToListAsync();
            foreach (var l in legacy) map[l.UserId] = l.ExternalId;
        }
        return map;
    }

    public async Task<List<ExamRosterRow>> GetRosterAsync(int courseId, int universityId)
    {
        var students = await (
            from sc in _context.StudentCourses
            join u in _context.Users on sc.StudentId equals u.UserId
            where sc.CourseId == courseId && u.UserType == UserTypes.Student && u.IsActive
            select new { u.UserId, u.FirstName, u.LastName, u.Email, u.LanguagePreference })
            .ToListAsync();
        var matriculas = await GetMatriculasAsync(universityId, students.Select(s => s.UserId).ToList());
        return students
            .Select(s => new ExamRosterRow
            {
                StudentId = s.UserId,
                Name = $"{s.FirstName} {s.LastName}".Trim(),
                Matricula = matriculas.GetValueOrDefault(s.UserId),
                Email = s.Email,
                LanguagePreference = s.LanguagePreference,
            })
            .OrderBy(s => s.Name)
            .ToList();
    }

    public async Task<List<StudentExamPin>> GetPinsAsync(int universityId, IReadOnlyCollection<int> userIds)
    {
        if (userIds.Count == 0) return new();
        return await _context.StudentExamPins
            .Where(p => p.UniversityId == universityId && userIds.Contains(p.UserId))
            .ToListAsync();
    }

    public async Task UpsertPinsAsync(IEnumerable<StudentExamPin> pins)
    {
        var now = DateTime.UtcNow;
        foreach (var pin in pins)
        {
            pin.UpdatedAt = now;
            if (pin.Id == 0)
            {
                pin.CreatedAt = now;
                _context.StudentExamPins.Add(pin);
            }
        }
        await _context.SaveChangesAsync();
    }

    public Task<StudentExamPin?> GetPinAsync(int universityId, int userId)
        => _context.StudentExamPins.FirstOrDefaultAsync(p => p.UniversityId == universityId && p.UserId == userId);
}
