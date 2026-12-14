using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Infrastructure.Services;

/// <inheritdoc cref="ICourseAccessService"/>
public class CourseAccessService : ICourseAccessService
{
    private readonly ICourseRepository _courses;
    private readonly IProfessorCourseRepository _professorCourses;
    private readonly IUserRepository _users;

    public CourseAccessService(
        ICourseRepository courses,
        IProfessorCourseRepository professorCourses,
        IUserRepository users)
    {
        _courses = courses;
        _professorCourses = professorCourses;
        _users = users;
    }

    public async Task<bool> CanAccessAsync(Course course, User currentUser)
    {
        if (currentUser.UserType == UserTypes.SuperAdmin)
            return true;

        if (currentUser.UserType is not (UserTypes.Manager or UserTypes.Tutor
            or UserTypes.PlatformCoordinator or UserTypes.Professor))
            return false;

        if (currentUser.UniversityId == null || course.UniversityId != currentUser.UniversityId)
            return false;

        if (currentUser.UserType != UserTypes.Professor)
            return true;

        if (await _professorCourses.IsProfessorAssignedToCourseAsync(currentUser.UserId, course.Id))
            return true;

        // The database decides who is an institution admin: a token can outlive a demotion.
        var me = await _users.GetByIdAsync(currentUser.UserId);
        return me?.IsAdmin == true && me.UniversityId == course.UniversityId;
    }

    public async Task EnsureAccessAsync(Course course, User currentUser)
    {
        if (!await CanAccessAsync(course, currentUser))
            throw new UnauthorizedAccessException("Access denied: you cannot work on this discipline");
    }

    public async Task<Course> GetAccessibleCourseAsync(int courseId, User currentUser)
    {
        var course = await _courses.GetWithDetailsAsync(courseId);
        if (course == null || course.DeletedAt != null)
            throw new KeyNotFoundException($"Course {courseId} not found");

        await EnsureAccessAsync(course, currentUser);
        return course;
    }

    public async Task<CourseAccessScope> GetScopeAsync(User currentUser, int? universityId = null)
    {
        if (currentUser.UserType == UserTypes.SuperAdmin)
            return universityId is > 0 ? new CourseAccessScope(universityId, null) : CourseAccessScope.None;

        if (currentUser.UserType is not (UserTypes.Manager or UserTypes.Tutor
            or UserTypes.PlatformCoordinator or UserTypes.Professor))
            return CourseAccessScope.None;

        if (currentUser.UniversityId is not > 0)
            return CourseAccessScope.None;

        if (currentUser.UserType != UserTypes.Professor)
            return new CourseAccessScope(currentUser.UniversityId, null);

        // The database decides who is an institution admin: a token can outlive a demotion.
        var me = await _users.GetByIdAsync(currentUser.UserId);
        return me?.IsAdmin == true && me.UniversityId == currentUser.UniversityId
            ? new CourseAccessScope(currentUser.UniversityId, null)
            : new CourseAccessScope(currentUser.UniversityId, currentUser.UserId);
    }
}
