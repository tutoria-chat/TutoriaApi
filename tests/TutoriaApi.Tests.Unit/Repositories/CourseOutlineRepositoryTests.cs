using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Entities;
using TutoriaApi.Infrastructure.Data;
using TutoriaApi.Infrastructure.Repositories;
using Xunit;

namespace TutoriaApi.Tests.Unit.Repositories;

/// <summary>Module order (Position) and task placement (Assignment.ModuleId) in the course outline.</summary>
public class CourseOutlineRepositoryTests : IDisposable
{
    private readonly TutoriaDbContext _context;
    private readonly ModuleRepository _modules;
    private readonly AssignmentRepository _assignments;

    public CourseOutlineRepositoryTests()
    {
        var options = new DbContextOptionsBuilder<TutoriaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new TutoriaDbContext(options);
        _modules = new ModuleRepository(_context);
        _assignments = new AssignmentRepository(_context);

        var university = new University { Id = 1, Name = "U", Code = "U" };
        _context.Universities.Add(university);
        _context.Courses.AddRange(
            new Course { Id = 1, Name = "C1", Code = "C1", UniversityId = 1 },
            new Course { Id = 2, Name = "C2", Code = "C2", UniversityId = 1 });
        _context.Modules.AddRange(
            Mod(10, 1, "Beta", 1),
            Mod(11, 1, "Alfa", 1),      // same position as Beta: name breaks the tie
            Mod(12, 1, "Gama", 0),
            Mod(13, 1, "Removido", 9, active: false),
            Mod(20, 2, "Outro curso", 5));
        _context.Users.Add(new User
        {
            UserId = 100, Username = "p", Email = "p@t.com", FirstName = "P", LastName = "R", UserType = "professor", UniversityId = 1,
        });
        _context.Assignments.AddRange(
            Task(1, moduleId: 10), Task(2, moduleId: 11), Task(3, moduleId: null));
        _context.SaveChanges();
    }

    private static Module Mod(int id, int courseId, string name, int position, bool active = true) => new()
    {
        Id = id, CourseId = courseId, Name = name, Code = $"M{id}", SystemPrompt = "", Position = position, IsActive = active,
    };

    private static Assignment Task(int id, int? moduleId) => new()
    {
        Id = id, CourseId = 1, ModuleId = moduleId, Title = $"T{id}", DueDate = new DateTime(2027, 1, id, 0, 0, 0, DateTimeKind.Utc),
        S3Key = "k", OriginalFileName = "f.pdf", ContentType = "application/pdf", CreatedByUserId = 100, IsPublished = true,
    };

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task GetOutlineByCourseIdAsync_ActiveOnly_ByPositionThenName()
    {
        var outline = await _modules.GetOutlineByCourseIdAsync(1);
        Assert.Equal(new[] { 12, 11, 10 }, outline.Select(m => m.Id));
    }

    [Fact]
    public async Task SearchAsync_WithCourseId_UsesOutlineOrder()
    {
        var (items, total) = await _modules.SearchAsync(1, null, null, null, 1, 10);
        Assert.Equal(3, total);
        Assert.Equal(new[] { 12, 11, 10 }, items.Select(m => m.Id));
    }

    [Fact]
    public async Task GetMaxPositionAsync_IgnoresRemovedModules()
    {
        Assert.Equal(1, await _modules.GetMaxPositionAsync(1));
        Assert.Null(await _modules.GetMaxPositionAsync(99));
    }

    [Fact]
    public async Task SetPositionsAsync_SavesNewPositions()
    {
        await _modules.SetPositionsAsync(new Dictionary<int, int> { [10] = 0, [11] = 1, [12] = 2 });

        var outline = await _modules.GetOutlineByCourseIdAsync(1);
        Assert.Equal(new[] { 10, 11, 12 }, outline.Select(m => m.Id));
        Assert.Equal(5, (await _context.Modules.FindAsync(20))!.Position);
    }

    [Fact]
    public async Task ClearAssignmentPlacementsAsync_UnplacesOnlyThatModule()
    {
        var cleared = await _modules.ClearAssignmentPlacementsAsync(10);

        Assert.Equal(1, cleared);
        Assert.Null((await _context.Assignments.FindAsync(1))!.ModuleId);
        Assert.Equal(11, (await _context.Assignments.FindAsync(2))!.ModuleId);
    }

    [Fact]
    public async Task GetPagedByCourseIdAsync_ModuleFilter_ReturnsOnlyPlacedTasks()
    {
        var (items, total) = await _assignments.GetPagedByCourseIdAsync(1, 1, 20, true, moduleId: 11);

        Assert.Equal(1, total);
        Assert.Equal(2, items.Single().Id);
        Assert.Equal("Alfa", items.Single().Module?.Name);
    }

    [Fact]
    public async Task GetPagedByCourseIdAsync_NoModuleFilter_ReturnsWholeCourse()
    {
        var (_, total) = await _assignments.GetPagedByCourseIdAsync(1, 1, 20);
        Assert.Equal(3, total);
    }

    [Fact]
    public async Task GetPublishedByCourseIdAsync_ModuleFilter()
    {
        var items = await _assignments.GetPublishedByCourseIdAsync(1, 10);
        Assert.Equal(1, items.Single().Id);
    }
}
