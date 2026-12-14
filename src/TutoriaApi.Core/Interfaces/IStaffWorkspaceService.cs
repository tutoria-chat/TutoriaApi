using TutoriaApi.Core.DTOs;
using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

/// <summary>
/// The staff home ("what needs me today") and the corrections inbox. Scope comes from
/// <see cref="ICourseAccessService.GetScopeAsync"/>: professors see the disciplines they teach (all of
/// the institution when institution admin), managers/coordinators/tutors their institution, super
/// admins the institution they ask for and nothing without one.
/// </summary>
public interface IStaffWorkspaceService
{
    public const int MaxCourses = 200;
    public const int MaxUpcoming = 20;
    public const int UpcomingDays = 14;
    public const int HomeInboxSize = 10;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    Task<StaffHomeResponse> GetHomeAsync(User currentUser, int? universityId);

    /// <summary>
    /// Throws <see cref="ArgumentException"/> for an unknown kind, <see cref="KeyNotFoundException"/> /
    /// <see cref="UnauthorizedAccessException"/> for a discipline that does not exist or is out of reach.
    /// </summary>
    Task<StaffCorrectionsResponse> GetCorrectionsAsync(User currentUser, int? universityId, int? courseId,
        string? kind, int page, int size);
}
