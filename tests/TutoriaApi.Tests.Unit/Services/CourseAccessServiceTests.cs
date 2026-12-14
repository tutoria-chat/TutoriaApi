using Moq;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Services;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

public class CourseAccessServiceTests
{
    private readonly Mock<ICourseRepository> _courses = new();
    private readonly Mock<IProfessorCourseRepository> _professorCourses = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly CourseAccessService _service;

    private static readonly Course Course = new() { Id = 14, Name = "Cálculo I", Code = "CALC1", UniversityId = 9 };

    public CourseAccessServiceTests()
    {
        _service = new CourseAccessService(_courses.Object, _professorCourses.Object, _users.Object);
    }

    private static User Caller(string userType, int? universityId, int userId = 7)
        => new()
        {
            UserId = userId,
            Username = "caller",
            Email = "caller@example.com",
            FirstName = "Test",
            LastName = "Caller",
            UserType = userType,
            UniversityId = universityId,
        };

    /// <summary>The professor's row as the database has it (the source of truth for IsAdmin).</summary>
    private static User Stored(int universityId, bool isAdmin)
    {
        var user = Caller(UserTypes.Professor, universityId);
        user.IsAdmin = isAdmin;
        return user;
    }

    [Fact]
    public async Task CanAccessAsync_SuperAdmin_AnyInstitution()
    {
        Assert.True(await _service.CanAccessAsync(Course, Caller(UserTypes.SuperAdmin, null)));
    }

    [Theory]
    [InlineData(UserTypes.Manager)]
    [InlineData(UserTypes.Tutor)]
    [InlineData(UserTypes.PlatformCoordinator)]
    public async Task CanAccessAsync_InstitutionStaff_OwnInstitution(string userType)
    {
        Assert.True(await _service.CanAccessAsync(Course, Caller(userType, 9)));
        _professorCourses.Verify(r => r.IsProfessorAssignedToCourseAsync(It.IsAny<int>(), It.IsAny<int>()), Times.Never);
    }

    [Theory]
    [InlineData(UserTypes.Manager)]
    [InlineData(UserTypes.Tutor)]
    [InlineData(UserTypes.PlatformCoordinator)]
    [InlineData(UserTypes.Professor)]
    public async Task CanAccessAsync_StaffOfAnotherInstitution_Denied(string userType)
    {
        _professorCourses.Setup(r => r.IsProfessorAssignedToCourseAsync(7, 14)).ReturnsAsync(true);

        Assert.False(await _service.CanAccessAsync(Course, Caller(userType, 10)));
    }

    [Fact]
    public async Task CanAccessAsync_StaffWithoutInstitution_Denied()
    {
        Assert.False(await _service.CanAccessAsync(Course, Caller(UserTypes.Manager, null)));
    }

    [Fact]
    public async Task CanAccessAsync_AssignedProfessor_Allowed()
    {
        _professorCourses.Setup(r => r.IsProfessorAssignedToCourseAsync(7, 14)).ReturnsAsync(true);

        Assert.True(await _service.CanAccessAsync(Course, Caller(UserTypes.Professor, 9)));
        _users.Verify(r => r.GetByIdAsync(It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task CanAccessAsync_UnassignedProfessor_Denied()
    {
        _professorCourses.Setup(r => r.IsProfessorAssignedToCourseAsync(7, 14)).ReturnsAsync(false);
        _users.Setup(r => r.GetByIdAsync(7)).ReturnsAsync(Stored(9, false));

        Assert.False(await _service.CanAccessAsync(Course, Caller(UserTypes.Professor, 9)));
    }

    [Fact]
    public async Task CanAccessAsync_UnassignedInstitutionAdminProfessor_Allowed()
    {
        _professorCourses.Setup(r => r.IsProfessorAssignedToCourseAsync(7, 14)).ReturnsAsync(false);
        _users.Setup(r => r.GetByIdAsync(7)).ReturnsAsync(Stored(9, true));

        Assert.True(await _service.CanAccessAsync(Course, Caller(UserTypes.Professor, 9)));
    }

    [Fact]
    public async Task CanAccessAsync_AdminFlagOnlyInToken_IsNotTrusted()
    {
        // The token still says admin, the database says demoted.
        _professorCourses.Setup(r => r.IsProfessorAssignedToCourseAsync(7, 14)).ReturnsAsync(false);
        _users.Setup(r => r.GetByIdAsync(7)).ReturnsAsync(Stored(9, false));
        var caller = Caller(UserTypes.Professor, 9);
        caller.IsAdmin = true;

        Assert.False(await _service.CanAccessAsync(Course, caller));
    }

    [Fact]
    public async Task CanAccessAsync_AdminProfessorMovedToAnotherInstitution_Denied()
    {
        _professorCourses.Setup(r => r.IsProfessorAssignedToCourseAsync(7, 14)).ReturnsAsync(false);
        _users.Setup(r => r.GetByIdAsync(7)).ReturnsAsync(Stored(10, true));

        Assert.False(await _service.CanAccessAsync(Course, Caller(UserTypes.Professor, 9)));
    }

    [Theory]
    [InlineData(UserTypes.Student)]
    [InlineData("something_else")]
    public async Task CanAccessAsync_StudentsAndUnknownRoles_Denied(string userType)
    {
        Assert.False(await _service.CanAccessAsync(Course, Caller(userType, 9)));
    }

    [Fact]
    public async Task EnsureAccessAsync_Denied_Throws()
    {
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.EnsureAccessAsync(Course, Caller(UserTypes.Manager, 10)));
    }

    [Fact]
    public async Task GetAccessibleCourseAsync_Allowed_ReturnsTheCourse()
    {
        _courses.Setup(r => r.GetWithDetailsAsync(14)).ReturnsAsync(Course);

        var result = await _service.GetAccessibleCourseAsync(14, Caller(UserTypes.Manager, 9));

        Assert.Same(Course, result);
    }

    [Fact]
    public async Task GetAccessibleCourseAsync_Missing_ThrowsNotFound()
    {
        _courses.Setup(r => r.GetWithDetailsAsync(99)).ReturnsAsync((Course?)null);

        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.GetAccessibleCourseAsync(99, Caller(UserTypes.SuperAdmin, null)));
    }

    [Fact]
    public async Task GetAccessibleCourseAsync_RemovedFromList_ThrowsNotFound()
    {
        var removed = new Course { Id = 15, Name = "Antiga", Code = "OLD", UniversityId = 9, DeletedAt = DateTime.UtcNow };
        _courses.Setup(r => r.GetWithDetailsAsync(15)).ReturnsAsync(removed);

        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.GetAccessibleCourseAsync(15, Caller(UserTypes.Manager, 9)));
    }

    [Fact]
    public async Task GetAccessibleCourseAsync_OtherInstitution_ThrowsUnauthorized()
    {
        _courses.Setup(r => r.GetWithDetailsAsync(14)).ReturnsAsync(Course);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.GetAccessibleCourseAsync(14, Caller(UserTypes.Manager, 10)));
    }

    // ─── GetScopeAsync ───────────────────────────────────────────────────

    [Fact]
    public async Task GetScopeAsync_SuperAdminWithoutInstitution_IsEmpty()
    {
        var scope = await _service.GetScopeAsync(Caller(UserTypes.SuperAdmin, null));
        Assert.True(scope.IsEmpty);
    }

    [Fact]
    public async Task GetScopeAsync_SuperAdminWithInstitution_WholeInstitution()
    {
        var scope = await _service.GetScopeAsync(Caller(UserTypes.SuperAdmin, null), 9);
        Assert.Equal(new CourseAccessScope(9, null), scope);
    }

    [Theory]
    [InlineData(UserTypes.Manager)]
    [InlineData(UserTypes.Tutor)]
    [InlineData(UserTypes.PlatformCoordinator)]
    public async Task GetScopeAsync_InstitutionStaff_OwnInstitutionIgnoringRequested(string userType)
    {
        var scope = await _service.GetScopeAsync(Caller(userType, 9), 42);
        Assert.Equal(new CourseAccessScope(9, null), scope);
    }

    [Fact]
    public async Task GetScopeAsync_Professor_OnlyAssignedCourses()
    {
        _users.Setup(r => r.GetByIdAsync(7)).ReturnsAsync(Stored(9, isAdmin: false));
        var scope = await _service.GetScopeAsync(Caller(UserTypes.Professor, 9));
        Assert.Equal(new CourseAccessScope(9, 7), scope);
    }

    [Fact]
    public async Task GetScopeAsync_InstitutionAdminProfessor_WholeInstitution()
    {
        _users.Setup(r => r.GetByIdAsync(7)).ReturnsAsync(Stored(9, isAdmin: true));
        var scope = await _service.GetScopeAsync(Caller(UserTypes.Professor, 9));
        Assert.Equal(new CourseAccessScope(9, null), scope);
    }

    [Fact]
    public async Task GetScopeAsync_AdminOfAnotherInstitution_OnlyAssignedCourses()
    {
        _users.Setup(r => r.GetByIdAsync(7)).ReturnsAsync(Stored(5, isAdmin: true));
        var scope = await _service.GetScopeAsync(Caller(UserTypes.Professor, 9));
        Assert.Equal(new CourseAccessScope(9, 7), scope);
    }

    [Theory]
    [InlineData(UserTypes.Student)]
    [InlineData("unknown")]
    public async Task GetScopeAsync_NonStaff_IsEmpty(string userType)
    {
        Assert.True((await _service.GetScopeAsync(Caller(userType, 9), 9)).IsEmpty);
    }

    [Fact]
    public async Task GetScopeAsync_StaffWithoutInstitution_IsEmpty()
    {
        Assert.True((await _service.GetScopeAsync(Caller(UserTypes.Manager, null))).IsEmpty);
    }
}
