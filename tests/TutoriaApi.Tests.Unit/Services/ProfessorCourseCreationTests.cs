using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Services;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

/// <summary>University.AllowProfessorCourseCreation: the setting and the professor's creation path.</summary>
public class ProfessorCourseCreationTests
{
    private readonly Mock<IUniversityRepository> _universities = new();
    private readonly Mock<ICourseRepository> _courses = new();
    private readonly Mock<IAuditLogService> _audit = new();

    private static User Caller(string type, int? universityId, int id = 7) => new()
    {
        UserId = id, Username = "caller", Email = "c@t.com", FirstName = "C", LastName = "L", UserType = type,
        UniversityId = universityId,
    };

    private UniversityService UniversityService() => new(_universities.Object, Mock.Of<IUserUniversityRepository>(),
        _audit.Object, Mock.Of<ILogger<UniversityService>>());

    private CourseService CourseService() => new(_courses.Object, _universities.Object, Mock.Of<IUserRepository>(),
        Mock.Of<IModuleRepository>(), _audit.Object);

    private void University(bool allow) => _universities.Setup(u => u.GetByIdAsync(3))
        .ReturnsAsync(new University { Id = 3, Name = "Uni", Code = "U", AllowProfessorCourseCreation = allow });

    [Theory]
    [InlineData("super_admin", null)]
    [InlineData("manager", 3)]
    public async Task SetSetting_AllowedCallers_UpdateAndAudit(string type, int? universityId)
    {
        University(false);

        Assert.True(await UniversityService().SetProfessorCourseCreationAsync(3, true, Caller(type, universityId)));

        _universities.Verify(u => u.SetAllowProfessorCourseCreationAsync(3, true), Times.Once);
        _audit.Verify(a => a.LogAsync(7, "caller", 3, "UpdateCourseCreationSetting", "University", 3, "Uni",
            It.Is<Dictionary<string, (object?, object?)>>(d => Equals(d["AllowProfessorCourseCreation"].Item2, true))), Times.Once);
    }

    [Theory]
    [InlineData("manager", 4)]
    [InlineData("professor", 3)]
    [InlineData("tutor", 3)]
    [InlineData("platform_coordinator", 3)]
    public async Task SetSetting_OtherCallers_Refused(string type, int? universityId)
    {
        University(false);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            UniversityService().SetProfessorCourseCreationAsync(3, true, Caller(type, universityId)));
        _universities.Verify(u => u.SetAllowProfessorCourseCreationAsync(It.IsAny<int>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task SetSetting_Unchanged_NoWriteNoAudit()
    {
        University(true);
        Assert.True(await UniversityService().SetProfessorCourseCreationAsync(3, true, Caller("manager", 3)));
        _universities.Verify(u => u.SetAllowProfessorCourseCreationAsync(It.IsAny<int>(), It.IsAny<bool>()), Times.Never);
        _audit.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SetSetting_UnknownUniversity_NotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            UniversityService().SetProfessorCourseCreationAsync(3, true, Caller("super_admin", null)));
    }

    private static Course NewCourse(int universityId = 3) => new() { Name = "Nova", Code = "N1", UniversityId = universityId };

    [Fact]
    public async Task CreateAsProfessor_SettingOff_Refused()
    {
        University(false);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            CourseService().CreateAsProfessorAsync(NewCourse(), Caller("professor", 3)));
        _courses.Verify(c => c.AddAsync(It.IsAny<Course>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsProfessor_OtherInstitution_Refused()
    {
        University(true);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            CourseService().CreateAsProfessorAsync(NewCourse(), Caller("professor", 4)));
    }

    [Fact]
    public async Task CreateAsProfessor_NotAProfessor_Refused()
    {
        University(true);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            CourseService().CreateAsProfessorAsync(NewCourse(), Caller("tutor", 3)));
    }

    [Fact]
    public async Task CreateAsProfessor_SettingOn_CreatesAndAssigns()
    {
        University(true);
        _courses.Setup(c => c.AddAsync(It.IsAny<Course>())).ReturnsAsync((Course c) => { c.Id = 40; return c; });

        var created = await CourseService().CreateAsProfessorAsync(NewCourse(), Caller("professor", 3));

        Assert.Equal(40, created.Id);
        _courses.Verify(c => c.AssignProfessorAsync(40, 7), Times.Once);
        _audit.Verify(a => a.LogAsync(7, "caller", 3, "AssignProfessor", "ProfessorCourseAssignment", 40,
            It.IsAny<string?>(), It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
    }
}
