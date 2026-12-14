using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.DTOs;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;
using TutoriaApi.Infrastructure.Data;
using TutoriaApi.Infrastructure.Repositories;
using Xunit;
using FileEntity = TutoriaApi.Core.Entities.File;

namespace TutoriaApi.Tests.Unit.Repositories;

public class StaffWorkspaceRepositoryTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
    private readonly TutoriaDbContext _context;
    private readonly StaffWorkspaceRepository _repository;

    private static readonly CourseAccessScope Uni1 = new(1, null);
    private static readonly CourseAccessScope Prof10 = new(1, 10);

    public StaffWorkspaceRepositoryTests()
    {
        var options = new DbContextOptionsBuilder<TutoriaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new TutoriaDbContext(options);
        _repository = new StaffWorkspaceRepository(_context);
        Seed();
    }

    public void Dispose() => _context.Dispose();

    private static User Person(int id, string type, int uni, string first) => new()
    {
        UserId = id, Username = $"u{id}", Email = $"u{id}@t.com", FirstName = first, LastName = "Silva",
        UserType = type, UniversityId = uni,
    };

    private void Seed()
    {
        _context.Universities.AddRange(
            new University { Id = 1, Name = "Uni A", Code = "A", HasExams = true },
            new University { Id = 2, Name = "Uni B", Code = "B", HasExams = true });
        _context.Users.AddRange(
            Person(10, "professor", 1, "Ana"),
            Person(20, "student", 1, "Bruno"),
            Person(21, "student", 1, "Carla"),
            Person(30, "student", 2, "Davi"));

        _context.Courses.AddRange(
            new Course { Id = 1, Name = "Biologia", Code = "BIO", UniversityId = 1 },
            new Course { Id = 2, Name = "Anatomia", Code = "ANA", UniversityId = 1 },
            new Course { Id = 3, Name = "Removida", Code = "DEL", UniversityId = 1, DeletedAt = Now.AddDays(-1) },
            new Course { Id = 4, Name = "Outra", Code = "OUT", UniversityId = 2 });
        _context.ProfessorCourses.Add(new ProfessorCourse { ProfessorId = 10, CourseId = 1 });

        _context.Modules.AddRange(
            new Module { Id = 1, Name = "M1", Code = "M1", SystemPrompt = "Seja gentil", CourseId = 1 },
            new Module { Id = 2, Name = "M2", Code = "M2", SystemPrompt = "  ", CourseId = 1 },
            new Module { Id = 3, Name = "M3", Code = "M3", SystemPrompt = "", CourseId = 2 },
            new Module { Id = 4, Name = "M4", Code = "M4", SystemPrompt = "x", CourseId = 4 });
        _context.Files.AddRange(
            new FileEntity { Id = 1, Name = "a.pdf", FileType = "pdf", ModuleId = 1 },
            new FileEntity { Id = 2, Name = "b.pdf", FileType = "pdf", ModuleId = 2 },
            new FileEntity { Id = 3, Name = "off.pdf", FileType = "pdf", ModuleId = 1, IsActive = false },
            new FileEntity { Id = 4, Name = "other.pdf", FileType = "pdf", ModuleId = 4 });
        _context.ModuleAccessTokens.AddRange(
            new ModuleAccessToken { Id = 1, Token = "t1", Name = "k1", ModuleId = 1 },
            new ModuleAccessToken { Id = 2, Token = "t2", Name = "k2", ModuleId = 1, ExpiresAt = Now.AddDays(-1) },
            new ModuleAccessToken { Id = 3, Token = "t3", Name = "k3", ModuleId = 3, IsActive = false });
        _context.LtiContextMappings.Add(new LtiContextMapping { Id = 1, LtiRegistrationId = 1, ContextId = "ctx", CourseId = 2 });
        _context.StudentCourses.AddRange(
            new StudentCourse { StudentId = 20, CourseId = 1 },
            new StudentCourse { StudentId = 21, CourseId = 1 },
            new StudentCourse { StudentId = 30, CourseId = 4 });

        // Exams: one per course of A, one in B.
        _context.Exams.AddRange(
            new Exam { Id = 1, CourseId = 1, Title = "P1", CreatedByUserId = 10, IsVisible = true,
                AvailabilityMode = ExamRules.ModeSchedule, OpensAt = Now.AddDays(2), ClosesAt = Now.AddDays(3) },
            new Exam { Id = 2, CourseId = 2, Title = "P2", CreatedByUserId = 10, IsVisible = true,
                AvailabilityMode = ExamRules.ModeSchedule, OpensAt = Now.AddDays(-2), ClosesAt = Now.AddDays(20) },
            new Exam { Id = 3, CourseId = 4, Title = "PB", CreatedByUserId = 99, IsVisible = true,
                AvailabilityMode = ExamRules.ModeSchedule, OpensAt = Now.AddDays(1), ClosesAt = Now.AddDays(2) });
        _context.ExamQuestions.AddRange(
            new ExamQuestion { Id = 1, ExamId = 1, Position = 1, Type = "open", Text = "Q1", Points = 1 },
            new ExamQuestion { Id = 2, ExamId = 1, Position = 2, Type = "open", Text = "Q2", Points = 1 });

        _context.ExamAttempts.AddRange(
            // pending: submitted
            new ExamAttempt { Id = 1, ExamId = 1, StudentId = 20, AttemptNumber = 1, Status = ExamRules.AttemptSubmitted,
                StartedAt = Now.AddHours(-5), SubmittedAt = Now.AddHours(-4) },
            // pending: time ran out while in progress
            new ExamAttempt { Id = 2, ExamId = 1, StudentId = 21, AttemptNumber = 1, Status = ExamRules.AttemptInProgress,
                StartedAt = Now.AddHours(-9), DeadlineAt = Now.AddHours(-8) },
            // still writing
            new ExamAttempt { Id = 3, ExamId = 2, StudentId = 20, AttemptNumber = 1, Status = ExamRules.AttemptInProgress,
                StartedAt = Now.AddMinutes(-5), DeadlineAt = Now.AddHours(1) },
            // approved (with an open appeal)
            new ExamAttempt { Id = 4, ExamId = 2, StudentId = 21, AttemptNumber = 1, Status = ExamRules.AttemptSubmitted,
                StartedAt = Now.AddDays(-3), SubmittedAt = Now.AddDays(-3), ReviewStatus = ExamRules.ReviewApproved },
            // other institution
            new ExamAttempt { Id = 5, ExamId = 3, StudentId = 30, AttemptNumber = 1, Status = ExamRules.AttemptSubmitted,
                StartedAt = Now.AddHours(-2), SubmittedAt = Now.AddHours(-1) });
        _context.ExamAnswers.Add(new ExamAnswer { Id = 1, AttemptId = 1, QuestionId = 1, ReviewedAt = Now });
        _context.ExamGradeAppeals.AddRange(
            new ExamGradeAppeal { Id = 1, AttemptId = 4, StudentId = 21, Message = "Revisar", CreatedAt = Now.AddDays(-2) },
            new ExamGradeAppeal { Id = 2, AttemptId = 4, StudentId = 21, Message = "Ok", CreatedAt = Now.AddDays(-1),
                Status = ExamRules.AppealAnswered },
            new ExamGradeAppeal { Id = 3, AttemptId = 5, StudentId = 30, Message = "B", CreatedAt = Now.AddDays(-1) });

        _context.Assignments.AddRange(
            new Assignment { Id = 1, CourseId = 1, Title = "Resumo", DueDate = Now.AddDays(1), IsPublished = true,
                S3Key = "k", OriginalFileName = "a", ContentType = "x", CreatedByUserId = 10 },
            new Assignment { Id = 2, CourseId = 1, Title = "Rascunho", DueDate = Now.AddDays(1), IsPublished = false,
                S3Key = "k", OriginalFileName = "a", ContentType = "x", CreatedByUserId = 10 },
            new Assignment { Id = 3, CourseId = 4, Title = "De B", DueDate = Now.AddDays(1), IsPublished = true,
                S3Key = "k", OriginalFileName = "a", ContentType = "x", CreatedByUserId = 99 });
        _context.CourseEvents.AddRange(
            new CourseEvent { Id = 1, CourseId = 2, Title = "Aula extra", EventType = "class", StartsAtUtc = Now.AddDays(5), CreatedByUserId = 10 },
            new CourseEvent { Id = 2, CourseId = 1, AssignmentId = 1, Title = "Resumo", EventType = "assignment",
                StartsAtUtc = Now.AddDays(1), CreatedByUserId = 10 },
            new CourseEvent { Id = 3, CourseId = 2, Title = "Longe", EventType = "class", StartsAtUtc = Now.AddDays(30), CreatedByUserId = 10 });
        _context.SaveChanges();
    }

    [Fact]
    public async Task GetCoursesAsync_Institution_CountsAndOrderByName()
    {
        var rows = await _repository.GetCoursesAsync(Uni1, Now, 200);

        Assert.Equal(new[] { "Anatomia", "Biologia" }, rows.Select(r => r.Name));
        var bio = rows.Single(r => r.Id == 1);
        Assert.Equal("Uni A", bio.UniversityName);
        Assert.Equal(2, bio.ModulesCount);
        Assert.Equal(2, bio.StudentsCount);
        Assert.Equal(2, bio.FilesCount); // the inactive file does not count
        Assert.Equal(1, bio.ActiveKeysCount); // expired key does not count
        Assert.True(bio.HasAssistantInstructions);
        Assert.False(bio.HasLtiLink);

        var ana = rows.Single(r => r.Id == 2);
        Assert.Equal(0, ana.ActiveKeysCount);
        Assert.True(ana.HasLtiLink);
        Assert.False(ana.HasAssistantInstructions);
    }

    [Fact]
    public async Task GetCoursesAsync_CourseWideInstructions_CountAsAssistantInstructions()
    {
        // Anatomia's only module has an empty prompt: the course-wide default is what the assistant uses.
        var anatomia = _context.Courses.Single(c => c.Id == 2);
        anatomia.AssistantInstructions = "Use exemplos clínicos.";
        _context.SaveChanges();

        var rows = await _repository.GetCoursesAsync(Uni1, Now, 200);

        Assert.True(rows.Single(r => r.Id == 2).HasAssistantInstructions);
    }

    [Fact]
    public async Task GetCoursesAsync_Professor_OnlyAssigned()
    {
        var rows = await _repository.GetCoursesAsync(Prof10, Now, 200);
        Assert.Equal(1, Assert.Single(rows).Id);
    }

    [Fact]
    public async Task GetCoursesAsync_Limit_IsApplied()
    {
        Assert.Single(await _repository.GetCoursesAsync(Uni1, Now, 1));
    }

    [Fact]
    public async Task GetPendingCountsByCourseAsync_AttemptsAndAppeals()
    {
        var counts = await _repository.GetPendingCountsByCourseAsync(Uni1, Now);
        Assert.Equal(2, counts[1]); // submitted + expired
        Assert.Equal(1, counts[2]); // the open appeal
        Assert.False(counts.ContainsKey(4));
    }

    [Fact]
    public async Task GetDeadlinesAsync_SourcesInWindow_Ascending()
    {
        var rows = await _repository.GetDeadlinesAsync(Uni1, Now, Now.AddDays(14), 200);

        Assert.Equal(new[]
        {
            StaffItemKinds.Assignment, StaffItemKinds.ExamOpens, StaffItemKinds.ExamCloses, StaffItemKinds.Event,
        }, rows.Select(r => r.Kind));
        Assert.Equal(1, rows[0].AssignmentId);
        Assert.Equal(1, rows[1].ExamId);
        Assert.DoesNotContain(rows, r => r.CourseId == 4);
        Assert.DoesNotContain(rows, r => r.Title == "Rascunho");
    }

    [Fact]
    public async Task GetCorrectionCountsAsync_ScopeAndCourse()
    {
        Assert.Equal((2, 1), await _repository.GetCorrectionCountsAsync(Uni1, null, Now));
        Assert.Equal((2, 0), await _repository.GetCorrectionCountsAsync(Uni1, 1, Now));
        Assert.Equal((2, 0), await _repository.GetCorrectionCountsAsync(Prof10, null, Now));
        Assert.Equal((0, 0), await _repository.GetCorrectionCountsAsync(Uni1, 4, Now));
    }

    [Fact]
    public async Task GetPendingAttemptsAsync_OldestFirstWithCounts()
    {
        var rows = await _repository.GetPendingAttemptsAsync(Uni1, null, Now, 10);

        Assert.Equal(new[] { 2, 1 }, rows.Select(r => r.AttemptId));
        Assert.Equal(Now.AddHours(-8), rows[0].SubmittedAt); // deadline stands in for the submission
        Assert.Equal(1, rows[1].ReviewedCount);
        Assert.Equal(2, rows[1].ExamQuestionCount);
        Assert.Equal("Bruno", rows[1].StudentFirstName);
    }

    [Fact]
    public async Task GetOpenAppealsAsync_OnlyOpenInScope()
    {
        var row = Assert.Single(await _repository.GetOpenAppealsAsync(Uni1, null, 10));
        Assert.Equal(1, row.AppealId);
        Assert.Equal(4, row.AttemptId);
        Assert.Equal(2, row.ExamId);
        Assert.Equal(StaffItemKinds.Appeal, row.Kind);
    }

    [Fact]
    public async Task ExamsOfInstitutionWithoutProvas_AreLeftOut()
    {
        var uni = await _context.Universities.FindAsync(1);
        uni!.HasExams = false;
        await _context.SaveChangesAsync();

        Assert.Equal((0, 0), await _repository.GetCorrectionCountsAsync(Uni1, null, Now));
    }
}
