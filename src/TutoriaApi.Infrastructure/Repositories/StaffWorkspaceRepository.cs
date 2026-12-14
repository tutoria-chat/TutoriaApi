using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.DTOs;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Infrastructure.Repositories;

/// <inheritdoc cref="IStaffWorkspaceRepository"/>
public class StaffWorkspaceRepository : IStaffWorkspaceRepository
{
    private readonly TutoriaDbContext _context;

    public StaffWorkspaceRepository(TutoriaDbContext context)
    {
        _context = context;
    }

    /// <summary>Non-removed disciplines of the scope's institution (only the assigned ones for a professor).</summary>
    private IQueryable<Course> ScopedCourses(CourseAccessScope scope)
    {
        var universityId = scope.UniversityId ?? -1;
        var professorId = scope.AssignedProfessorId;
        var courses = _context.Courses.Where(c => c.DeletedAt == null && c.UniversityId == universityId);
        if (professorId != null)
        {
            courses = courses.Where(c => _context.ProfessorCourses
                .Any(pc => pc.CourseId == c.Id && pc.ProfessorId == professorId.Value));
        }
        return courses;
    }

    private IQueryable<Course> ScopedCourses(CourseAccessScope scope, int? courseId)
    {
        var courses = ScopedCourses(scope);
        return courseId != null ? courses.Where(c => c.Id == courseId.Value) : courses;
    }

    /// <summary>Exams of disciplines in scope whose institution has the Provas module.</summary>
    private IQueryable<Exam> ScopedExams(CourseAccessScope scope, int? courseId)
    {
        var courses = ScopedCourses(scope, courseId);
        return _context.Exams.Where(e => e.DeletedAt == null
            && courses.Any(c => c.Id == e.CourseId && c.University.HasExams));
    }

    /// <summary>Attempts the student finished (or whose time ran out) that nobody approved yet.</summary>
    private IQueryable<ExamAttempt> PendingAttempts(CourseAccessScope scope, int? courseId, DateTime nowUtc)
    {
        var exams = ScopedExams(scope, courseId);
        return _context.ExamAttempts.Where(a => a.ReviewStatus == ExamRules.ReviewPending
            && (a.Status == ExamRules.AttemptSubmitted || a.Status == ExamRules.AttemptExpired
                || (a.Status == ExamRules.AttemptInProgress && a.DeadlineAt != null && a.DeadlineAt <= nowUtc))
            && exams.Any(e => e.Id == a.ExamId));
    }

    private IQueryable<ExamGradeAppeal> OpenAppeals(CourseAccessScope scope, int? courseId)
    {
        var exams = ScopedExams(scope, courseId);
        return _context.ExamGradeAppeals.Where(ap => ap.Status == ExamRules.AppealOpen
            && _context.ExamAttempts.Any(a => a.Id == ap.AttemptId && exams.Any(e => e.Id == a.ExamId)));
    }

    public async Task<List<StaffCourseRow>> GetCoursesAsync(CourseAccessScope scope, DateTime nowUtc, int limit)
    {
        return await ScopedCourses(scope)
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Take(limit)
            .Select(c => new StaffCourseRow
            {
                Id = c.Id,
                Name = c.Name,
                Code = c.Code,
                UniversityId = c.UniversityId,
                UniversityName = c.University.Name,
                DeactivatedAt = c.DeactivatedAt,
                ModulesCount = _context.Modules.Count(m => m.CourseId == c.Id),
                StudentsCount = _context.StudentCourses.Count(sc => sc.CourseId == c.Id),
                FilesCount = _context.Files.Count(f => f.IsActive && f.ModuleId != null
                    && _context.Modules.Any(m => m.Id == f.ModuleId && m.CourseId == c.Id)),
                ActiveKeysCount = _context.ModuleAccessTokens.Count(t => t.IsActive
                    && (t.ExpiresAt == null || t.ExpiresAt > nowUtc)
                    && _context.Modules.Any(m => m.Id == t.ModuleId && m.CourseId == c.Id)),
                HasLtiLink = _context.LtiContextMappings.Any(l => l.CourseId == c.Id),
                // Course-wide default (AssistantInstructionsRule) or a module's own instructions.
                HasAssistantInstructions = (c.AssistantInstructions != null && c.AssistantInstructions.Trim() != "")
                    || _context.Modules.Any(m => m.CourseId == c.Id
                        && m.SystemPrompt != null && m.SystemPrompt.Trim() != ""),
            })
            .ToListAsync();
    }

    public async Task<Dictionary<int, int>> GetPendingCountsByCourseAsync(CourseAccessScope scope, DateTime nowUtc)
    {
        var attempts = await PendingAttempts(scope, null, nowUtc)
            .Join(_context.Exams, a => a.ExamId, e => e.Id, (a, e) => e.CourseId)
            .GroupBy(courseId => courseId)
            .Select(g => new { CourseId = g.Key, Count = g.Count() })
            .ToListAsync();
        var appeals = await OpenAppeals(scope, null)
            .Join(_context.ExamAttempts, ap => ap.AttemptId, a => a.Id, (ap, a) => a.ExamId)
            .Join(_context.Exams, examId => examId, e => e.Id, (examId, e) => e.CourseId)
            .GroupBy(courseId => courseId)
            .Select(g => new { CourseId = g.Key, Count = g.Count() })
            .ToListAsync();

        var counts = attempts.ToDictionary(r => r.CourseId, r => r.Count);
        foreach (var r in appeals)
            counts[r.CourseId] = counts.GetValueOrDefault(r.CourseId) + r.Count;
        return counts;
    }

    public async Task<List<StaffDeadlineRow>> GetDeadlinesAsync(CourseAccessScope scope, DateTime fromUtc, DateTime toUtc, int maxPerSource)
    {
        var courses = ScopedCourses(scope);

        var assignments = await _context.Assignments
            .Where(a => a.IsActive && a.IsPublished && a.DueDate >= fromUtc && a.DueDate <= toUtc
                && courses.Any(c => c.Id == a.CourseId))
            .OrderBy(a => a.DueDate)
            .Take(maxPerSource)
            .Select(a => new StaffDeadlineRow
            {
                Kind = StaffItemKinds.Assignment,
                Title = a.Title,
                CourseId = a.CourseId,
                CourseName = a.Course.Name,
                At = a.DueDate,
                AssignmentId = a.Id,
            })
            .ToListAsync();

        var exams = await ScopedExams(scope, null)
            .Where(e => e.IsVisible && e.AvailabilityMode == ExamRules.ModeSchedule
                && ((e.OpensAt >= fromUtc && e.OpensAt <= toUtc) || (e.ClosesAt >= fromUtc && e.ClosesAt <= toUtc)))
            .OrderBy(e => e.OpensAt >= fromUtc ? e.OpensAt : e.ClosesAt)
            .Take(maxPerSource)
            .Select(e => new { e.Id, e.Title, e.CourseId, CourseName = e.Course.Name, e.OpensAt, e.ClosesAt })
            .ToListAsync();

        var events = await _context.CourseEvents
            .Where(ev => ev.AssignmentId == null && ev.StartsAtUtc >= fromUtc && ev.StartsAtUtc <= toUtc
                && courses.Any(c => c.Id == ev.CourseId))
            .OrderBy(ev => ev.StartsAtUtc)
            .Take(maxPerSource)
            .Select(ev => new StaffDeadlineRow
            {
                Kind = StaffItemKinds.Event,
                Title = ev.Title,
                CourseId = ev.CourseId,
                CourseName = ev.Course!.Name,
                At = ev.StartsAtUtc,
            })
            .ToListAsync();

        var rows = new List<StaffDeadlineRow>(assignments.Count + exams.Count * 2 + events.Count);
        rows.AddRange(assignments);
        foreach (var e in exams)
        {
            if (e.OpensAt is { } opens && opens >= fromUtc && opens <= toUtc)
                rows.Add(new StaffDeadlineRow
                {
                    Kind = StaffItemKinds.ExamOpens, Title = e.Title, CourseId = e.CourseId,
                    CourseName = e.CourseName, At = opens, ExamId = e.Id,
                });
            if (e.ClosesAt is { } closes && closes >= fromUtc && closes <= toUtc)
                rows.Add(new StaffDeadlineRow
                {
                    Kind = StaffItemKinds.ExamCloses, Title = e.Title, CourseId = e.CourseId,
                    CourseName = e.CourseName, At = closes, ExamId = e.Id,
                });
        }
        rows.AddRange(events);
        return rows.OrderBy(r => r.At).ToList();
    }

    public async Task<(int ExamAttempts, int Appeals)> GetCorrectionCountsAsync(CourseAccessScope scope, int? courseId, DateTime nowUtc)
    {
        var attempts = await PendingAttempts(scope, courseId, nowUtc).CountAsync();
        var appeals = await OpenAppeals(scope, courseId).CountAsync();
        return (attempts, appeals);
    }

    public async Task<List<StaffCorrectionRow>> GetPendingAttemptsAsync(CourseAccessScope scope, int? courseId, DateTime nowUtc, int take)
    {
        if (take <= 0) return new();
        return await PendingAttempts(scope, courseId, nowUtc)
            .Select(a => new StaffCorrectionRow
            {
                Kind = StaffItemKinds.ExamAttempt,
                ExamId = a.ExamId,
                ExamTitle = a.Exam.Title,
                CourseId = a.Exam.CourseId,
                CourseName = a.Exam.Course.Name,
                AttemptId = a.Id,
                AppealId = null,
                StudentId = a.StudentId,
                StudentFirstName = a.Student.FirstName,
                StudentLastName = a.Student.LastName,
                SubmittedAt = a.SubmittedAt ?? a.DeadlineAt ?? a.StartedAt,
                QuestionOrderJson = a.QuestionOrderJson,
                ExamQuestionCount = _context.ExamQuestions.Count(q => q.ExamId == a.ExamId),
                ReviewedCount = _context.ExamAnswers.Count(x => x.AttemptId == a.Id && x.ReviewedAt != null),
            })
            .OrderBy(r => r.SubmittedAt).ThenBy(r => r.AttemptId)
            .Take(take)
            .ToListAsync();
    }

    public async Task<List<StaffCorrectionRow>> GetOpenAppealsAsync(CourseAccessScope scope, int? courseId, int take)
    {
        if (take <= 0) return new();
        return await OpenAppeals(scope, courseId)
            .OrderBy(ap => ap.CreatedAt).ThenBy(ap => ap.Id)
            .Take(take)
            .Select(ap => new StaffCorrectionRow
            {
                Kind = StaffItemKinds.Appeal,
                ExamId = ap.Attempt.ExamId,
                ExamTitle = ap.Attempt.Exam.Title,
                CourseId = ap.Attempt.Exam.CourseId,
                CourseName = ap.Attempt.Exam.Course.Name,
                AttemptId = ap.AttemptId,
                AppealId = ap.Id,
                StudentId = ap.StudentId,
                StudentFirstName = ap.Attempt.Student.FirstName,
                StudentLastName = ap.Attempt.Student.LastName,
                SubmittedAt = ap.CreatedAt,
                QuestionOrderJson = ap.Attempt.QuestionOrderJson,
                ExamQuestionCount = _context.ExamQuestions.Count(q => q.ExamId == ap.Attempt.ExamId),
                ReviewedCount = _context.ExamAnswers.Count(x => x.AttemptId == ap.AttemptId && x.ReviewedAt != null),
            })
            .ToListAsync();
    }
}
