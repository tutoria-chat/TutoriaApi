using Moq;
using TutoriaApi.Core.DTOs;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Services;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

public class StaffWorkspaceServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
    private readonly Mock<IStaffWorkspaceRepository> _repo = new();
    private readonly Mock<ICourseAccessService> _access = new();
    private readonly Mock<IExamRepository> _exams = new();
    private readonly StaffWorkspaceService _service;

    private static readonly User Manager = new()
    {
        UserId = 1, Username = "m", Email = "m@t.com", FirstName = "M", LastName = "G", UserType = "manager", UniversityId = 1,
    };

    private static readonly CourseAccessScope Scope = new(1, null);

    public StaffWorkspaceServiceTests()
    {
        _service = new StaffWorkspaceService(_repo.Object, _access.Object, _exams.Object, new FixedClock(Now));
        _access.Setup(a => a.GetScopeAsync(Manager, It.IsAny<int?>())).ReturnsAsync(Scope);
        _exams.Setup(e => e.GetMatriculasAsync(It.IsAny<int>(), It.IsAny<IReadOnlyCollection<int>>()))
            .ReturnsAsync(new Dictionary<int, string?> { [20] = "M20" });
        _repo.Setup(r => r.GetCorrectionCountsAsync(It.IsAny<CourseAccessScope>(), It.IsAny<int?>(), Now)).ReturnsAsync((0, 0));
        _repo.Setup(r => r.GetCoursesAsync(Scope, Now, IStaffWorkspaceService.MaxCourses)).ReturnsAsync(new List<StaffCourseRow>());
        _repo.Setup(r => r.GetPendingCountsByCourseAsync(Scope, Now)).ReturnsAsync(new Dictionary<int, int>());
        _repo.Setup(r => r.GetDeadlinesAsync(Scope, Now, Now.AddDays(14), It.IsAny<int>())).ReturnsAsync(new List<StaffDeadlineRow>());
    }

    private sealed class FixedClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now);
    }

    private static StaffCorrectionRow Row(string kind, int attemptId, DateTime at, int? appealId = null, string? order = null)
        => new()
        {
            Kind = kind, ExamId = 7, ExamTitle = "P1", CourseId = 3, CourseName = "Bio", AttemptId = attemptId,
            AppealId = appealId, StudentId = 20, StudentFirstName = "Ana", StudentLastName = "Lima", SubmittedAt = at,
            QuestionOrderJson = order, ExamQuestionCount = 4, ReviewedCount = 9,
        };

    [Fact]
    public async Task GetHomeAsync_EmptyScope_ReturnsEmptyWithoutQueries()
    {
        var superAdmin = new User { UserId = 2, Username = "s", Email = "s@t.com", FirstName = "S", LastName = "A", UserType = "super_admin" };
        _access.Setup(a => a.GetScopeAsync(superAdmin, null)).ReturnsAsync(CourseAccessScope.None);

        var home = await _service.GetHomeAsync(superAdmin, null);

        Assert.Empty(home.Courses);
        Assert.Empty(home.Upcoming);
        Assert.Equal(0, home.PendingReviewsTotal);
        _repo.Verify(r => r.GetCoursesAsync(It.IsAny<CourseAccessScope>(), It.IsAny<DateTime>(), It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task GetHomeAsync_BuildsCoursesSetupDeadlinesAndInbox()
    {
        _repo.Setup(r => r.GetCoursesAsync(Scope, Now, IStaffWorkspaceService.MaxCourses)).ReturnsAsync(new List<StaffCourseRow>
        {
            new() { Id = 3, Name = "Bio", Code = "B", UniversityId = 1, UniversityName = "U", ModulesCount = 1, FilesCount = 0,
                StudentsCount = 5, ActiveKeysCount = 0, HasLtiLink = true, HasAssistantInstructions = true },
            new() { Id = 4, Name = "Quím", Code = "Q", UniversityId = 1, UniversityName = "U" },
        });
        _repo.Setup(r => r.GetPendingCountsByCourseAsync(Scope, Now)).ReturnsAsync(new Dictionary<int, int> { [3] = 2 });
        var deadlines = Enumerable.Range(1, 25).Select(i => new StaffDeadlineRow
        {
            Kind = i == 2 ? StaffItemKinds.ExamOpens : StaffItemKinds.Event, Title = $"E{i}", CourseId = i <= 2 ? 3 : 9,
            CourseName = "Bio", At = Now.AddHours(i), ExamId = i == 2 ? 7 : null,
        }).Reverse().ToList();
        _repo.Setup(r => r.GetDeadlinesAsync(Scope, Now, Now.AddDays(14), It.IsAny<int>())).ReturnsAsync(deadlines);
        _repo.Setup(r => r.GetCorrectionCountsAsync(Scope, null, Now)).ReturnsAsync((1, 0));
        _repo.Setup(r => r.GetPendingAttemptsAsync(Scope, null, Now, 10)).ReturnsAsync(new List<StaffCorrectionRow>
        {
            Row(StaffItemKinds.ExamAttempt, 11, Now.AddHours(-1)),
        });

        var home = await _service.GetHomeAsync(Manager, null);

        var bio = home.Courses[0];
        Assert.Equal(2, bio.PendingReviews);
        Assert.Equal("E1", bio.NextDeadline!.Title);
        Assert.True(bio.Setup.HasModules);
        Assert.False(bio.Setup.HasMaterial);
        Assert.True(bio.Setup.HasStudents);
        Assert.True(bio.Setup.HasAccess); // LTI link counts as access
        Assert.True(bio.Setup.HasAssistantInstructions);
        Assert.Null(home.Courses[1].NextDeadline);
        Assert.Equal(0, home.Courses[1].PendingReviews);

        Assert.Equal(20, home.Upcoming.Count);
        Assert.Equal("E1", home.Upcoming[0].Title);
        Assert.Equal(7, home.Upcoming[1].ExamId);
        Assert.Equal(1, home.PendingReviewsTotal);
        var inbox = Assert.Single(home.PendingReviews);
        Assert.Equal("Ana Lima", inbox.StudentName);
        Assert.Equal("M20", inbox.Matricula);
        Assert.Equal(4, inbox.ReviewedCount); // never above the question count
    }

    [Fact]
    public async Task GetCorrectionsAsync_InvalidKind_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.GetCorrectionsAsync(Manager, null, null, "quiz", 1, 20));
    }

    [Fact]
    public async Task GetCorrectionsAsync_MergesKindsOldestFirstAndPages()
    {
        _repo.Setup(r => r.GetCorrectionCountsAsync(Scope, null, Now)).ReturnsAsync((2, 2));
        _repo.Setup(r => r.GetPendingAttemptsAsync(Scope, null, Now, It.IsAny<int>())).ReturnsAsync(new List<StaffCorrectionRow>
        {
            Row(StaffItemKinds.ExamAttempt, 1, Now.AddHours(-10), order: "[5,6]"),
            Row(StaffItemKinds.ExamAttempt, 2, Now.AddHours(-2)),
        });
        _repo.Setup(r => r.GetOpenAppealsAsync(Scope, null, It.IsAny<int>())).ReturnsAsync(new List<StaffCorrectionRow>
        {
            Row(StaffItemKinds.Appeal, 3, Now.AddHours(-5), appealId: 30),
            Row(StaffItemKinds.Appeal, 4, Now.AddHours(-1), appealId: 40),
        });

        var page2 = await _service.GetCorrectionsAsync(Manager, null, null, null, 2, 2);

        Assert.Equal(4, page2.Total);
        Assert.Equal(2, page2.Counts.ExamAttempts);
        Assert.Equal(2, page2.Counts.Appeals);
        Assert.Equal(new[] { 2, 4 }, page2.Items.Select(i => i.AttemptId));
        Assert.Equal(40, page2.Items[1].AppealId);

        var page1 = await _service.GetCorrectionsAsync(Manager, null, null, null, 1, 2);
        Assert.Equal(new[] { 1, 3 }, page1.Items.Select(i => i.AttemptId));
        Assert.Equal(2, page1.Items[0].QuestionCount); // the attempt's own question order
    }

    [Fact]
    public async Task GetCorrectionsAsync_KindFilter_QueriesOneSource()
    {
        _repo.Setup(r => r.GetCorrectionCountsAsync(Scope, null, Now)).ReturnsAsync((1, 3));
        _repo.Setup(r => r.GetOpenAppealsAsync(Scope, null, 20)).ReturnsAsync(new List<StaffCorrectionRow>
        {
            Row(StaffItemKinds.Appeal, 3, Now, appealId: 30),
        });

        var result = await _service.GetCorrectionsAsync(Manager, null, null, "appeal", 1, 20);

        Assert.Equal(3, result.Total);
        Assert.Single(result.Items);
        _repo.Verify(r => r.GetPendingAttemptsAsync(It.IsAny<CourseAccessScope>(), It.IsAny<int?>(), It.IsAny<DateTime>(), It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public async Task GetCorrectionsAsync_PagePastTheEnd_Empty()
    {
        _repo.Setup(r => r.GetCorrectionCountsAsync(Scope, null, Now)).ReturnsAsync((1, 0));
        var result = await _service.GetCorrectionsAsync(Manager, null, null, null, 5, 20);
        Assert.Empty(result.Items);
        Assert.Equal(1, result.Total);
    }

    [Fact]
    public async Task GetCorrectionsAsync_Course_ChecksAccessFirst()
    {
        _access.Setup(a => a.GetAccessibleCourseAsync(99, Manager)).ThrowsAsync(new UnauthorizedAccessException());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.GetCorrectionsAsync(Manager, null, 99, null, 1, 20));
        _repo.Verify(r => r.GetCorrectionCountsAsync(It.IsAny<CourseAccessScope>(), It.IsAny<int?>(), It.IsAny<DateTime>()), Times.Never);
    }

    [Fact]
    public async Task GetCorrectionsAsync_SuperAdminWithCourse_UsesTheCourseInstitution()
    {
        var superAdmin = new User { UserId = 2, Username = "s", Email = "s@t.com", FirstName = "S", LastName = "A", UserType = "super_admin" };
        _access.Setup(a => a.GetAccessibleCourseAsync(3, superAdmin))
            .ReturnsAsync(new Course { Id = 3, Name = "Bio", Code = "B", UniversityId = 5 });
        _access.Setup(a => a.GetScopeAsync(superAdmin, 5)).ReturnsAsync(new CourseAccessScope(5, null));
        _repo.Setup(r => r.GetCorrectionCountsAsync(new CourseAccessScope(5, null), 3, Now)).ReturnsAsync((0, 0));

        var result = await _service.GetCorrectionsAsync(superAdmin, null, 3, null, 1, 20);

        Assert.Equal(0, result.Total);
        _repo.Verify(r => r.GetCorrectionCountsAsync(new CourseAccessScope(5, null), 3, Now), Times.Once);
    }

    [Fact]
    public async Task GetCorrectionsAsync_SizeIsClamped()
    {
        var result = await _service.GetCorrectionsAsync(Manager, null, null, null, 0, 1000);
        Assert.Equal(1, result.Page);
        Assert.Equal(IStaffWorkspaceService.MaxPageSize, result.Size);
    }

    [Theory]
    [InlineData(null, 4)]
    [InlineData("", 4)]
    [InlineData("[]", 4)]
    [InlineData("not json", 4)]
    [InlineData("[1,2,2]", 2)]
    public void QuestionCount_UsesAttemptOrderWhenPresent(string? order, int expected)
    {
        Assert.Equal(expected, StaffWorkspaceService.QuestionCount(Row(StaffItemKinds.ExamAttempt, 1, Now, order: order)));
    }
}
