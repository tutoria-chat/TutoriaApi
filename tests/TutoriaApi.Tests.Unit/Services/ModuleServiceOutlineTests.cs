using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;
using TutoriaApi.Infrastructure.Helpers;
using TutoriaApi.Infrastructure.Services;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

/// <summary>Module position on create, placements cleared on delete, prompt changes audit-logged.</summary>
public class ModuleServiceOutlineTests
{
    private readonly Mock<IModuleRepository> _modules = new();
    private readonly Mock<ICourseRepository> _courses = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly ModuleService _service;

    private static readonly User Manager = new()
    {
        UserId = 2, Username = "mgr", Email = "m@t.com", FirstName = "M", LastName = "G", UserType = "manager", UniversityId = 10,
    };

    public ModuleServiceOutlineTests()
    {
        var options = new DbContextOptionsBuilder<TutoriaDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var helper = new AccessControlHelper(new TutoriaDbContext(options), Mock.Of<ILogger<AccessControlHelper>>());
        _service = new ModuleService(_modules.Object, Mock.Of<IFileRepository>(), _courses.Object,
            Mock.Of<ISqsMessagingService>(), helper, _audit.Object);
        _courses.Setup(c => c.GetByIdAsync(5)).ReturnsAsync(new Course { Id = 5, Name = "C", Code = "C", UniversityId = 10 });
        _modules.Setup(r => r.GetByCourseIdAsync(5)).ReturnsAsync(new List<Module>());
        _modules.Setup(r => r.AddAsync(It.IsAny<Module>())).ReturnsAsync((Module m) => { m.Id = 50; return m; });
    }

    private static Module NewModule(string? prompt = "Instruções") => new()
    {
        Name = "Limites", Code = "LIM", SystemPrompt = prompt!, CourseId = 5, Year = 2026,
    };

    [Fact]
    public async Task CreateAsync_GoesToTheEndOfTheOutline()
    {
        _modules.Setup(r => r.GetMaxPositionAsync(5)).ReturnsAsync(3);

        var created = await _service.CreateAsync(NewModule(), Manager);

        Assert.Equal(4, created.Position);
    }

    [Fact]
    public async Task CreateAsync_FirstModuleOfCourse_PositionZero()
    {
        _modules.Setup(r => r.GetMaxPositionAsync(5)).ReturnsAsync((int?)null);

        var created = await _service.CreateAsync(NewModule(), Manager);

        Assert.Equal(0, created.Position);
    }

    [Fact]
    public async Task CreateAsync_EmptyPrompt_Allowed_FollowsCourseDefault()
    {
        var created = await _service.CreateAsync(NewModule(""), Manager);
        Assert.Equal("", created.SystemPrompt);
    }

    [Fact]
    public async Task CreateAsync_NullPrompt_StoredAsEmpty()
    {
        var created = await _service.CreateAsync(NewModule(null), Manager);
        Assert.Equal("", created.SystemPrompt);
    }

    [Fact]
    public async Task DeleteAsync_ClearsTaskPlacements()
    {
        var module = NewModule();
        module.Id = 50;
        _modules.Setup(r => r.GetByIdAsync(50)).ReturnsAsync(module);

        await _service.DeleteAsync(50, Manager);

        Assert.False(module.IsActive);
        _modules.Verify(r => r.ClearAssignmentPlacementsAsync(50), Times.Once);
    }

    [Fact]
    public async Task UpdateAsync_PromptCleared_IsAuditLogged()
    {
        var stored = NewModule("Antigas");
        stored.Id = 50;
        _modules.Setup(r => r.GetByIdAsync(50)).ReturnsAsync(stored);
        var incoming = NewModule("");
        incoming.Id = 50;

        var updated = await _service.UpdateAsync(50, incoming, Manager);

        Assert.Equal("", updated.SystemPrompt);
        _audit.Verify(a => a.LogAsync(2, "mgr", 10, "Update", "Module", 50, It.IsAny<string?>(),
            It.Is<Dictionary<string, (object? OldValue, object? NewValue)>>(c =>
                (string)c["SystemPrompt"].OldValue! == "Antigas" && (string)c["SystemPrompt"].NewValue! == "")),
            Times.Once);
    }

    [Fact]
    public async Task UpdateAsync_KeepsPosition()
    {
        var stored = NewModule();
        stored.Id = 50;
        stored.Position = 7;
        _modules.Setup(r => r.GetByIdAsync(50)).ReturnsAsync(stored);
        var incoming = NewModule("Novas");

        var updated = await _service.UpdateAsync(50, incoming, Manager);

        Assert.Equal(7, updated.Position);
    }
}

public class CourseServiceOutlineTests
{
    [Fact]
    public async Task GetCourseWithFullDetailsAsync_ModulesComeFromTheOutline()
    {
        var courses = new Mock<ICourseRepository>();
        var modules = new Mock<IModuleRepository>();
        var course = new Course
        {
            Id = 5, Name = "C", Code = "C", UniversityId = 10,
            // Navigation may hold removed modules and any order: the outline decides.
            Modules = [new Module { Id = 9, Name = "Removido", Code = "R", SystemPrompt = "", IsActive = false }],
        };
        courses.Setup(c => c.GetWithFullDetailsAsync(5)).ReturnsAsync(course);
        modules.Setup(m => m.GetOutlineByCourseIdAsync(5)).ReturnsAsync([
            new Module { Id = 2, Name = "B", Code = "B", SystemPrompt = "", Position = 0 },
            new Module { Id = 1, Name = "A", Code = "A", SystemPrompt = "", Position = 1 },
        ]);
        modules.Setup(m => m.GetFileCountsAsync(It.IsAny<IEnumerable<int>>())).ReturnsAsync(new Dictionary<int, int>());
        modules.Setup(m => m.GetTokenCountsAsync(It.IsAny<IEnumerable<int>>())).ReturnsAsync(new Dictionary<int, int>());
        var service = new CourseService(courses.Object, Mock.Of<IUniversityRepository>(), Mock.Of<IUserRepository>(),
            modules.Object, Mock.Of<IAuditLogService>());

        var vm = await service.GetCourseWithFullDetailsAsync(5);

        Assert.Equal(new[] { 2, 1 }, vm!.Modules.Select(m => m.Id));
    }
}
