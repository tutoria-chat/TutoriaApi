using System.Text.Json;
using TutoriaApi.Core.DTOs;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Infrastructure.Services;

/// <inheritdoc cref="IStaffWorkspaceService"/>
public class StaffWorkspaceService : IStaffWorkspaceService
{
    private readonly IStaffWorkspaceRepository _repository;
    private readonly ICourseAccessService _courseAccess;
    private readonly IExamRepository _exams;
    private readonly TimeProvider _clock;

    public StaffWorkspaceService(IStaffWorkspaceRepository repository, ICourseAccessService courseAccess,
        IExamRepository exams, TimeProvider clock)
    {
        _repository = repository;
        _courseAccess = courseAccess;
        _exams = exams;
        _clock = clock;
    }

    private DateTime UtcNow => _clock.GetUtcNow().UtcDateTime;

    public async Task<StaffHomeResponse> GetHomeAsync(User currentUser, int? universityId)
    {
        var scope = await _courseAccess.GetScopeAsync(currentUser, universityId);
        if (scope.IsEmpty) return new StaffHomeResponse();

        var now = UtcNow;
        var courses = await _repository.GetCoursesAsync(scope, now, IStaffWorkspaceService.MaxCourses);
        var pending = await _repository.GetPendingCountsByCourseAsync(scope, now);
        var deadlines = await _repository.GetDeadlinesAsync(scope, now, now.AddDays(IStaffWorkspaceService.UpcomingDays),
            IStaffWorkspaceService.MaxCourses);
        var inbox = await PageAsync(scope, null, null, 0, IStaffWorkspaceService.HomeInboxSize, now);

        var nextByCourse = deadlines
            .GroupBy(d => d.CourseId)
            .ToDictionary(g => g.Key, g => g.OrderBy(d => d.At).First());

        return new StaffHomeResponse
        {
            Courses = courses.Select(c =>
            {
                var next = nextByCourse.GetValueOrDefault(c.Id);
                return new StaffHomeCourse
                {
                    Id = c.Id,
                    Name = c.Name,
                    Code = c.Code,
                    UniversityId = c.UniversityId,
                    UniversityName = c.UniversityName,
                    DeactivatedAt = c.DeactivatedAt,
                    ModulesCount = c.ModulesCount,
                    StudentsCount = c.StudentsCount,
                    FilesCount = c.FilesCount,
                    ActiveKeysCount = c.ActiveKeysCount,
                    HasLtiLink = c.HasLtiLink,
                    HasAssistantInstructions = c.HasAssistantInstructions,
                    PendingReviews = pending.GetValueOrDefault(c.Id),
                    NextDeadline = next == null ? null : new StaffNextDeadline { Kind = next.Kind, Title = next.Title, At = next.At },
                    Setup = new StaffCourseSetup
                    {
                        HasModules = c.ModulesCount > 0,
                        HasMaterial = c.FilesCount > 0,
                        HasAssistantInstructions = c.HasAssistantInstructions,
                        HasStudents = c.StudentsCount > 0,
                        HasAccess = c.ActiveKeysCount > 0 || c.HasLtiLink,
                    },
                };
            }).ToList(),
            PendingReviews = inbox.Items,
            PendingReviewsTotal = inbox.Total,
            Upcoming = deadlines
                .OrderBy(d => d.At)
                .Take(IStaffWorkspaceService.MaxUpcoming)
                .Select(d => new StaffUpcomingItem
                {
                    Kind = d.Kind,
                    Title = d.Title,
                    CourseId = d.CourseId,
                    CourseName = d.CourseName,
                    At = d.At,
                    ExamId = d.ExamId,
                    AssignmentId = d.AssignmentId,
                })
                .ToList(),
        };
    }

    public async Task<StaffCorrectionsResponse> GetCorrectionsAsync(User currentUser, int? universityId, int? courseId,
        string? kind, int page, int size)
    {
        kind = string.IsNullOrWhiteSpace(kind) ? null : kind.Trim().ToLowerInvariant();
        if (kind is not (null or StaffItemKinds.ExamAttempt or StaffItemKinds.Appeal))
            throw new ArgumentException("Tipo inválido (use exam_attempt ou appeal).");
        page = Math.Max(1, page);
        size = size <= 0 ? IStaffWorkspaceService.DefaultPageSize : Math.Min(size, IStaffWorkspaceService.MaxPageSize);

        CourseAccessScope scope;
        if (courseId is > 0)
        {
            // One discipline: it must exist and be within reach (403/404 otherwise, never an empty 200).
            var course = await _courseAccess.GetAccessibleCourseAsync(courseId.Value, currentUser);
            scope = await _courseAccess.GetScopeAsync(currentUser, course.UniversityId);
            if (scope.IsEmpty || scope.UniversityId != course.UniversityId)
                scope = new CourseAccessScope(course.UniversityId, null);
        }
        else
        {
            scope = await _courseAccess.GetScopeAsync(currentUser, universityId);
            courseId = null;
        }

        var result = new StaffCorrectionsResponse { Page = page, Size = size };
        if (scope.IsEmpty) return result;

        var paged = await PageAsync(scope, courseId, kind, (page - 1) * size, size, UtcNow);
        result.Items = paged.Items;
        result.Total = paged.Total;
        result.Counts = paged.Counts;
        return result;
    }

    private async Task<(List<StaffCorrectionItem> Items, int Total, StaffCorrectionCounts Counts)> PageAsync(
        CourseAccessScope scope, int? courseId, string? kind, int skip, int take, DateTime now)
    {
        var (attemptCount, appealCount) = await _repository.GetCorrectionCountsAsync(scope, courseId, now);
        var counts = new StaffCorrectionCounts { ExamAttempts = attemptCount, Appeals = appealCount };
        var total = kind switch
        {
            StaffItemKinds.ExamAttempt => attemptCount,
            StaffItemKinds.Appeal => appealCount,
            _ => attemptCount + appealCount,
        };
        if (skip >= total) return (new List<StaffCorrectionItem>(), total, counts);

        // Oldest first across both kinds: the first skip+take of each, merged.
        var window = skip + take;
        var rows = new List<StaffCorrectionRow>();
        if (kind != StaffItemKinds.Appeal && attemptCount > 0)
            rows.AddRange(await _repository.GetPendingAttemptsAsync(scope, courseId, now, window));
        if (kind != StaffItemKinds.ExamAttempt && appealCount > 0)
            rows.AddRange(await _repository.GetOpenAppealsAsync(scope, courseId, window));

        var pageRows = rows
            .OrderBy(r => r.SubmittedAt).ThenBy(r => r.Kind).ThenBy(r => r.AppealId ?? r.AttemptId)
            .Skip(skip).Take(take)
            .ToList();

        var matriculas = await _exams.GetMatriculasAsync(scope.UniversityId!.Value,
            pageRows.Select(r => r.StudentId).Distinct().ToList());

        var items = pageRows.Select(r =>
        {
            var questionCount = QuestionCount(r);
            return new StaffCorrectionItem
            {
                Kind = r.Kind,
                ExamId = r.ExamId,
                ExamTitle = r.ExamTitle,
                CourseId = r.CourseId,
                CourseName = r.CourseName,
                AttemptId = r.AttemptId,
                AppealId = r.AppealId,
                StudentName = $"{r.StudentFirstName} {r.StudentLastName}".Trim() is { Length: > 0 } name ? name : $"#{r.StudentId}",
                Matricula = matriculas.GetValueOrDefault(r.StudentId),
                SubmittedAt = r.SubmittedAt,
                ReviewedCount = Math.Min(r.ReviewedCount, questionCount),
                QuestionCount = questionCount,
            };
        }).ToList();

        return (items, total, counts);
    }

    /// <summary>Questions the student got: the attempt's own order when recorded, else the whole exam.</summary>
    public static int QuestionCount(StaffCorrectionRow row)
    {
        if (!string.IsNullOrWhiteSpace(row.QuestionOrderJson))
        {
            try
            {
                var order = JsonSerializer.Deserialize<List<int>>(row.QuestionOrderJson);
                if (order is { Count: > 0 }) return order.Distinct().Count();
            }
            catch (JsonException)
            {
                // fall back to the exam's questions
            }
        }
        return row.ExamQuestionCount;
    }
}
