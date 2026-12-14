using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;
using TutoriaApi.Infrastructure.Helpers;
using TutoriaApi.Infrastructure.Services;
using Xunit;
using FileEntity = TutoriaApi.Core.Entities.File;

namespace TutoriaApi.Tests.Unit.Services;

/// <summary>
/// Leaks found by the cross-tenant integration sweep (2026-12-14): staff of one institution reached
/// another institution's access keys, professors, agents and files. Each guard is pinned here.
/// </summary>
public class CrossTenantGuardTests
{
    private static User Staff(string type, int universityId, int id = 1, bool isAdmin = false) => new()
    {
        UserId = id, Username = "u", Email = "u@t.com", FirstName = "U", LastName = "S", UserType = type,
        UniversityId = universityId, IsAdmin = isAdmin,
    };

    private static AccessControlHelper Helper()
    {
        var options = new DbContextOptionsBuilder<TutoriaDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        return new AccessControlHelper(new TutoriaDbContext(options), Mock.Of<ILogger<AccessControlHelper>>());
    }

    // ─── Module access keys ─────────────────────────────────────────────

    private readonly Mock<IModuleAccessTokenRepository> _tokens = new();
    private readonly Mock<IModuleRepository> _modules = new();
    private readonly Mock<ICourseRepository> _courses = new();
    private readonly Mock<ICourseAccessService> _access = new();

    private ModuleAccessTokenService TokenService() => new(_tokens.Object, _modules.Object, _courses.Object, Helper(),
        Mock.Of<IAuditLogService>(), _access.Object);

    private static ModuleAccessToken KeyOfOtherInstitution()
    {
        var course = new Course { Id = 9, Name = "B", Code = "B", UniversityId = 2 };
        return new ModuleAccessToken
        {
            Id = 5, Token = "secret", Name = "k", ModuleId = 3,
            Module = new Module { Id = 3, Name = "M", Code = "M", SystemPrompt = "", CourseId = 9, Course = course },
        };
    }

    private void DenyCourse() => _access.Setup(a => a.EnsureAccessAsync(It.Is<Course>(c => c.Id == 9), It.IsAny<User>()))
        .ThrowsAsync(new UnauthorizedAccessException());

    [Fact]
    public async Task AccessKey_Get_OtherInstitution_Throws()
    {
        _tokens.Setup(t => t.GetWithDetailsAsync(5)).ReturnsAsync(KeyOfOtherInstitution());
        DenyCourse();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => TokenService().GetWithDetailsAsync(5, Staff("manager", 1)));
    }

    [Fact]
    public async Task AccessKey_Get_WithoutUser_KeepsOldBehaviour()
    {
        _tokens.Setup(t => t.GetWithDetailsAsync(5)).ReturnsAsync(KeyOfOtherInstitution());
        DenyCourse();
        Assert.NotNull(await TokenService().GetWithDetailsAsync(5));
    }

    [Fact]
    public async Task AccessKey_UpdateAndDelete_OtherInstitution_ThrowBeforeWriting()
    {
        _tokens.Setup(t => t.GetWithDetailsAsync(5)).ReturnsAsync(KeyOfOtherInstitution());
        DenyCourse();
        var service = TokenService();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.UpdateAsync(5, "x", null, false, null, null, Staff("manager", 1)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.DeleteAsync(5, Staff("manager", 1)));
        _tokens.Verify(t => t.UpdateAsync(It.IsAny<ModuleAccessToken>()), Times.Never);
        _tokens.Verify(t => t.DeleteAsync(It.IsAny<ModuleAccessToken>()), Times.Never);
    }

    [Fact]
    public async Task AccessKey_Create_OnOtherInstitutionModule_Throws()
    {
        _modules.Setup(m => m.GetWithDetailsAsync(3)).ReturnsAsync(KeyOfOtherInstitution().Module);
        DenyCourse();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            TokenService().CreateAsync(3, "k", null, true, true, null, Staff("manager", 1)));
        _tokens.Verify(t => t.AddAsync(It.IsAny<ModuleAccessToken>()), Times.Never);
    }

    // ─── Professors ─────────────────────────────────────────────────────

    private readonly Mock<IUserRepository> _users = new();

    private ProfessorService ProfessorService() => new(_users.Object, Mock.Of<IUniversityRepository>(),
        Mock.Of<IProfessorCourseRepository>(), _courses.Object, Helper());

    private void ProfessorOfInstitution(int universityId)
    {
        var professor = Staff("professor", universityId, id: 50);
        _users.Setup(u => u.GetProfessorByIdWithUniversityAsync(50)).ReturnsAsync(professor);
        _users.Setup(u => u.GetByIdAsync(50)).ReturnsAsync(professor);
    }

    [Theory]
    [InlineData("manager", false)]
    [InlineData("professor", true)]
    public async Task Professor_DeleteAndPassword_OtherInstitution_Throw(string type, bool isAdmin)
    {
        ProfessorOfInstitution(2);
        var caller = Staff(type, 1, isAdmin: isAdmin);
        var service = ProfessorService();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.DeleteAsync(50, caller));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ChangePasswordAsync(50, "N3w-Passw0rd!", caller));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.UpdateAsync(50, null, null, "X", null, null, null, null, caller));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetProfessorCourseIdsAsync(50, caller));
        _users.Verify(u => u.DeleteAsync(It.IsAny<User>()), Times.Never);
        _users.Verify(u => u.UpdateAsync(It.IsAny<User>()), Times.Never);
    }

    [Fact]
    public async Task Professor_Delete_SameInstitution_StillWorks()
    {
        ProfessorOfInstitution(1);
        await ProfessorService().DeleteAsync(50, Staff("manager", 1));
        _users.Verify(u => u.DeleteAsync(It.Is<User>(p => p.UserId == 50)), Times.Once);
    }

    [Fact]
    public async Task Professor_SuperAdmin_ReachesAnyInstitution()
    {
        ProfessorOfInstitution(2);
        await ProfessorService().ChangePasswordAsync(50, "N3w-Passw0rd!", new User
        {
            UserId = 99, Username = "root", Email = "r@t.com", FirstName = "R", LastName = "A", UserType = "super_admin",
        });
        _users.Verify(u => u.UpdateAsync(It.Is<User>(p => p.UserId == 50)), Times.Once);
    }

    // ─── Professor agents ───────────────────────────────────────────────

    [Fact]
    public async Task Agent_Create_ForProfessorOfOtherInstitution_Throws()
    {
        ProfessorOfInstitution(2);
        var service = new ProfessorAgentService(Mock.Of<IProfessorAgentRepository>(), Mock.Of<IProfessorAgentTokenRepository>(),
            _users.Object, Mock.Of<IAIModelRepository>());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.CreateAgentAsync(50, "Agente", null, null, null, null, requiredUniversityId: 1));
    }

    // ─── Files of professor agents ──────────────────────────────────────

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public async Task AgentFile_OnlyAgentInstitution(int callerUniversity, bool expected)
    {
        var files = new Mock<IFileRepository>();
        files.Setup(f => f.GetByIdAsync(7)).ReturnsAsync(new FileEntity { Id = 7, Name = "a", FileType = "pdf", ProfessorAgentId = 3 });
        files.Setup(f => f.GetProfessorAgentUniversityIdAsync(3)).ReturnsAsync(1);
        var service = new FileService(files.Object, _modules.Object, _courses.Object, Mock.Of<IBlobStorageService>(),
            Helper(), Mock.Of<IAuditLogService>());

        Assert.Equal(expected, await service.CanUserAccessFileAsync(7, Staff("manager", callerUniversity)));
    }
}
