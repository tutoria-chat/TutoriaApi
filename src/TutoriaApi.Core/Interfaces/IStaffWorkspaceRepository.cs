using TutoriaApi.Core.DTOs;

namespace TutoriaApi.Core.Interfaces;

/// <summary>
/// Grouped reads behind the staff home and the corrections inbox. Every method filters by a
/// <see cref="CourseAccessScope"/> (callers never pass an empty scope) and skips removed disciplines.
/// </summary>
public interface IStaffWorkspaceRepository
{
    /// <summary>Disciplines in scope with their counts, ordered by name, at most <paramref name="limit"/>.</summary>
    Task<List<StaffCourseRow>> GetCoursesAsync(CourseAccessScope scope, DateTime nowUtc, int limit);

    /// <summary>Pending corrections (attempts to review + open appeals) per discipline in scope.</summary>
    Task<Dictionary<int, int>> GetPendingCountsByCourseAsync(CourseAccessScope scope, DateTime nowUtc);

    /// <summary>
    /// Published assignment due dates, exam open/close times (scheduled, visible exams) and calendar
    /// events between the two instants, ascending, at most <paramref name="maxPerSource"/> of each source.
    /// </summary>
    Task<List<StaffDeadlineRow>> GetDeadlinesAsync(CourseAccessScope scope, DateTime fromUtc, DateTime toUtc, int maxPerSource);

    /// <summary>Totals of the inbox: attempts waiting for review and open appeals.</summary>
    Task<(int ExamAttempts, int Appeals)> GetCorrectionCountsAsync(CourseAccessScope scope, int? courseId, DateTime nowUtc);

    /// <summary>Oldest first, the first <paramref name="take"/> items of one kind.</summary>
    Task<List<StaffCorrectionRow>> GetPendingAttemptsAsync(CourseAccessScope scope, int? courseId, DateTime nowUtc, int take);

    /// <summary>Oldest first, the first <paramref name="take"/> open appeals.</summary>
    Task<List<StaffCorrectionRow>> GetOpenAppealsAsync(CourseAccessScope scope, int? courseId, int take);
}
