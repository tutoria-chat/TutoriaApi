using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

/// <summary>
/// The disciplines a staff member may work on, as a filter: every non-removed discipline of
/// <see cref="UniversityId"/>, and only those <see cref="AssignedProfessorId"/> is assigned to when set.
/// <see cref="None"/> (no institution) matches nothing.
/// </summary>
public sealed record CourseAccessScope(int? UniversityId, int? AssignedProfessorId)
{
    public static readonly CourseAccessScope None = new(null, null);

    public bool IsEmpty => UniversityId is null or <= 0;
}

/// <summary>
/// The single answer to "may this staff member work on this discipline?".
/// New features (content, activities, grades, sessions) must ask here instead of re-writing the rule.
/// </summary>
public interface ICourseAccessService
{
    /// <summary>
    /// Super admins: any discipline. Managers, tutors and coordinators: disciplines of their institution.
    /// Professors: disciplines they are assigned to, or any in their institution when they are
    /// institution admins (checked in the database, because a token can outlive a demotion).
    /// Students and unknown roles: never.
    /// </summary>
    Task<bool> CanAccessAsync(Course course, User currentUser);

    /// <summary>Throws <see cref="UnauthorizedAccessException"/> when <see cref="CanAccessAsync"/> is false.</summary>
    Task EnsureAccessAsync(Course course, User currentUser);

    /// <summary>
    /// Loads the discipline and checks access in one step.
    /// Throws <see cref="KeyNotFoundException"/> when it does not exist (or was removed from the list)
    /// and <see cref="UnauthorizedAccessException"/> when the caller may not work on it.
    /// </summary>
    Task<Course> GetAccessibleCourseAsync(int courseId, User currentUser);

    /// <summary>
    /// The same rule as <see cref="CanAccessAsync"/>, as a filter for lists. Super admins get the
    /// institution they ask for (<paramref name="universityId"/>) and nothing without one; staff always
    /// get their own institution (a requested one is ignored); students and unknown roles get nothing.
    /// </summary>
    Task<CourseAccessScope> GetScopeAsync(User currentUser, int? universityId = null);
}
