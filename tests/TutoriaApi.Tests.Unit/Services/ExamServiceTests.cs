using System.Text.Json;
using Microsoft.Extensions.Logging;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;
using TutoriaApi.Infrastructure.Services;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

/// <summary>Provas (graded exams), professor side.</summary>
public class ExamServiceTests
{
    private readonly Mock<IExamRepository> _repo = new();
    private readonly Mock<ICourseRepository> _courses = new();
    private readonly Mock<IEmailService> _email = new();
    private readonly Mock<IAuditLogService> _audit = new();
    private readonly ExamService _service;

    private static readonly User SuperAdmin = new()
    {
        UserId = 1, Username = "root", Email = "root@t.com", FirstName = "Root", LastName = "Admin", UserType = "super_admin",
    };

    private static readonly User Professor = new()
    {
        UserId = 2, Username = "prof", Email = "prof@t.com", FirstName = "Ana", LastName = "Prof",
        UserType = "professor", UniversityId = 10,
    };

    private static readonly User OtherUniProfessor = new()
    {
        UserId = 4, Username = "other", Email = "o@t.com", FirstName = "O", LastName = "P",
        UserType = "professor", UniversityId = 99,
    };

    private static readonly User Student = new()
    {
        UserId = 3, Username = "stu", Email = "stu@t.com", FirstName = "A", LastName = "S",
        UserType = "student", UniversityId = 10,
    };

    private readonly Mock<IGradeDeliveryService> _deliveries = new();
    private readonly Mock<IProfessorCourseRepository> _professorCourses = new();
    private readonly Mock<IUserRepository> _users = new();

    public ExamServiceTests()
    {
        _service = new ExamService(_repo.Object, _courses.Object, _email.Object, _audit.Object,
            _deliveries.Object, new CourseAccessService(_courses.Object, _professorCourses.Object, _users.Object),
            Mock.Of<ILogger<ExamService>>());
        // The test professor teaches every course unless a test says otherwise.
        _professorCourses.Setup(p => p.IsProfessorAssignedToCourseAsync(It.IsAny<int>(), It.IsAny<int>())).ReturnsAsync(true);
        _repo.Setup(r => r.GetAttemptCountsAsync(It.IsAny<IReadOnlyCollection<int>>()))
            .ReturnsAsync(new Dictionary<int, ExamAttemptCounts>());
        _repo.Setup(r => r.GetBankQuizzesAsync(It.IsAny<int>())).ReturnsAsync(new List<BankQuizRow>());
    }

    private static Course CourseWith(bool hasExams = true, int universityId = 10)
    {
        var course = new Course
        {
            Id = 5, Name = "Direito Penal", Code = "DP1", UniversityId = universityId,
            University = new University { Id = universityId, Name = "Uni", Code = "U", HasExams = hasExams },
        };
        course.Modules.Add(new Module { Id = 50, Name = "Módulo 1", Code = "M1", SystemPrompt = "", CourseId = 5 });
        return course;
    }

    private static Exam ExamOf(Course course, params ExamQuestion[] questions)
    {
        var exam = new Exam
        {
            Id = 7, CourseId = course.Id, Course = course, Title = "P1", AvailabilityMode = "manual",
            CreatedByUserId = 2,
        };
        exam.Questions.AddRange(questions);
        return exam;
    }

    private static ExamQuestion Mc(int id, int position = 1) => new()
    {
        Id = id, ExamId = 7, Position = position, Type = "multiple_choice", Text = $"Questão {id}",
        Points = 1, OptionsJson = "[\"a\",\"b\"]", CorrectOptionIndex = 0,
    };

    private static ExamQuestion Open(int id, int position = 1) => new()
    {
        Id = id, ExamId = 7, Position = position, Type = "open", Text = $"Discorra {id}", Points = 2,
    };

    private static ExamSettingsInput Settings(string mode = "manual", DateTime? opens = null, DateTime? closes = null,
        int attempts = 1, int? moduleId = null, int? timeLimit = 60)
        => new(moduleId, "P1", "Leia tudo", mode, opens, closes, timeLimit, attempts, true, false);

    private static ExamQuestionInput McInput(string text = "Qual é o prazo prescricional?", bool ack = false)
        => new("multiple_choice", text, 2, new List<string> { "1 ano", "2 anos", "3 anos" }, 1, null, ack);

    private void SetupExam(Exam exam, bool hasAttempts = false)
    {
        _repo.Setup(r => r.GetDetailAsync(exam.Id)).ReturnsAsync(exam);
        _repo.Setup(r => r.HasAttemptsAsync(exam.Id)).ReturnsAsync(hasAttempts);
    }

    // ---------------- access & feature gate ----------------

    [Fact]
    public async Task List_InstitutionWithoutModule_ThrowsNotContracted()
    {
        _courses.Setup(r => r.GetWithDetailsAsync(5)).ReturnsAsync(CourseWith(hasExams: false));
        await Assert.ThrowsAsync<ExamsNotContractedException>(() => _service.ListAsync(5, Professor));
    }

    [Fact]
    public async Task List_OtherUniversity_ThrowsUnauthorized()
    {
        _courses.Setup(r => r.GetWithDetailsAsync(5)).ReturnsAsync(CourseWith());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.ListAsync(5, OtherUniProfessor));
    }

    [Fact]
    public async Task List_Student_ThrowsUnauthorized()
    {
        _courses.Setup(r => r.GetWithDetailsAsync(5)).ReturnsAsync(CourseWith());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.ListAsync(5, Student));
    }

    [Fact]
    public async Task List_CourseMissing_ThrowsNotFound()
    {
        _courses.Setup(r => r.GetWithDetailsAsync(5)).ReturnsAsync((Course?)null);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ListAsync(5, Professor));
    }

    [Fact]
    public async Task List_ReturnsStatusAndCounts()
    {
        var course = CourseWith();
        _courses.Setup(r => r.GetWithDetailsAsync(5)).ReturnsAsync(course);
        var exam = ExamOf(course, Mc(1));
        exam.IsVisible = true;
        exam.IsOpen = true;
        _repo.Setup(r => r.GetByCourseAsync(5)).ReturnsAsync(new List<Exam> { exam });
        _repo.Setup(r => r.GetAttemptCountsAsync(It.IsAny<IReadOnlyCollection<int>>()))
            .ReturnsAsync(new Dictionary<int, ExamAttemptCounts> { [7] = new(3, 2) });

        var list = await _service.ListAsync(5, SuperAdmin);

        var entry = Assert.Single(list);
        Assert.Equal("open", entry.Status);
        Assert.Equal(3, entry.Attempts);
        Assert.Equal(2, entry.Submitted);
    }

    // ---------------- create / update ----------------

    [Fact]
    public async Task Create_Valid_SavesUtcAndAudits()
    {
        var course = CourseWith();
        _courses.Setup(r => r.GetWithDetailsAsync(5)).ReturnsAsync(course);
        Exam? saved = null;
        _repo.Setup(r => r.AddAsync(It.IsAny<Exam>())).Callback<Exam>(e => { e.Id = 7; saved = e; })
            .ReturnsAsync((Exam e) => e);
        _repo.Setup(r => r.GetDetailAsync(7)).ReturnsAsync(() => saved);

        var opens = new DateTime(2026, 12, 10, 13, 0, 0, DateTimeKind.Unspecified);
        var result = await _service.CreateAsync(5, Settings("schedule", opens, opens.AddHours(2), moduleId: 50), Professor);

        Assert.Equal(DateTimeKind.Utc, result.Exam.OpensAt!.Value.Kind);
        Assert.Equal(50, result.Exam.ModuleId);
        Assert.False(result.Exam.IsVisible);
        Assert.Equal(2, result.Exam.CreatedByUserId);
        _audit.Verify(a => a.LogAsync(2, "prof", 10, "Create", "Exam", 7, "P1", null), Times.Once);
    }

    [Fact]
    public async Task Create_ModuleOfAnotherCourse_Throws()
    {
        _courses.Setup(r => r.GetWithDetailsAsync(5)).ReturnsAsync(CourseWith());
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateAsync(5, Settings(moduleId: 999), Professor));
    }

    [Fact]
    public async Task Create_ScheduleWithOnlyOneDate_Throws()
    {
        _courses.Setup(r => r.GetWithDetailsAsync(5)).ReturnsAsync(CourseWith());
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.CreateAsync(5, Settings("schedule", DateTime.UtcNow, null), Professor));
    }

    [Fact]
    public async Task Create_ClosesBeforeOpens_Throws()
    {
        _courses.Setup(r => r.GetWithDetailsAsync(5)).ReturnsAsync(CourseWith());
        var now = DateTime.UtcNow;
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.CreateAsync(5, Settings("schedule", now, now.AddMinutes(-1)), Professor));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(601)]
    public async Task Create_TimeLimitOutOfRange_Throws(int minutes)
    {
        _courses.Setup(r => r.GetWithDetailsAsync(5)).ReturnsAsync(CourseWith());
        await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateAsync(5, Settings(timeLimit: minutes), Professor));
    }

    [Fact]
    public async Task Update_MultipleAttemptsWithOpenQuestion_Throws()
    {
        var course = CourseWith();
        SetupExam(ExamOf(course, Open(1)));
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => _service.UpdateAsync(7, Settings(attempts: 3), Professor));
        Assert.Contains("múltipla escolha", ex.Message);
    }

    [Fact]
    public async Task Update_LockedExamChangingAttempts_ThrowsLocked()
    {
        var course = CourseWith();
        SetupExam(ExamOf(course, Mc(1)), hasAttempts: true);
        await Assert.ThrowsAsync<ExamLockedException>(() => _service.UpdateAsync(7, Settings(attempts: 2), Professor));
    }

    [Fact]
    public async Task Update_LockedExamChangingDates_IsAllowed()
    {
        var course = CourseWith();
        var exam = ExamOf(course, Mc(1));
        exam.ShuffleQuestions = true; // Settings() keeps shuffle questions on, options off, 1 attempt
        SetupExam(exam, hasAttempts: true);
        var result = await _service.UpdateAsync(7, Settings(timeLimit: 90), Professor);
        Assert.Equal(90, result.Exam.TimeLimitMinutes);
    }

    [Fact]
    public async Task Update_SwitchingMode_ClosesManualExam()
    {
        var course = CourseWith();
        var exam = ExamOf(course, Mc(1));
        exam.IsOpen = true;
        SetupExam(exam);
        var now = DateTime.UtcNow;
        var result = await _service.UpdateAsync(7, Settings("schedule", now, now.AddHours(1)), Professor);
        Assert.False(result.Exam.IsOpen);
    }

    // ---------------- visibility / open ----------------

    [Fact]
    public async Task SetVisibility_WithoutQuestions_Throws()
    {
        SetupExam(ExamOf(CourseWith()));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.SetVisibilityAsync(7, true, Professor));
    }

    [Fact]
    public async Task SetVisibility_ScheduleWithoutDates_Throws()
    {
        var exam = ExamOf(CourseWith(), Mc(1));
        exam.AvailabilityMode = "schedule";
        SetupExam(exam);
        await Assert.ThrowsAsync<ArgumentException>(() => _service.SetVisibilityAsync(7, true, Professor));
    }

    [Fact]
    public async Task SetVisibility_Valid_ShowsAndAudits()
    {
        var exam = ExamOf(CourseWith(), Mc(1));
        SetupExam(exam);
        var result = await _service.SetVisibilityAsync(7, true, Professor);
        Assert.True(result.Exam.IsVisible);
        _audit.Verify(a => a.LogAsync(2, "prof", 10, "Update", "Exam", 7, "P1",
            It.Is<Dictionary<string, (object?, object?)>>(d => d.ContainsKey("IsVisible"))), Times.Once);
    }

    [Fact]
    public async Task SetOpen_ClosingAnOpenManualExam_MarksItClosed_ReopenClears()
    {
        var exam = ExamOf(CourseWith(), Mc(1));
        exam.IsVisible = true;
        exam.IsOpen = true;
        SetupExam(exam, hasAttempts: true);

        var closed = await _service.SetOpenAsync(7, false, Professor);
        Assert.NotNull(exam.ClosedAt);
        Assert.Equal("closed", closed.Status);

        var reopened = await _service.SetOpenAsync(7, true, Professor);
        Assert.Null(exam.ClosedAt);
        Assert.Equal("open", reopened.Status);
    }

    [Fact]
    public async Task SetOpen_ScheduleMode_Throws()
    {
        var exam = ExamOf(CourseWith(), Mc(1));
        exam.AvailabilityMode = "schedule";
        SetupExam(exam);
        await Assert.ThrowsAsync<ArgumentException>(() => _service.SetOpenAsync(7, true, Professor));
    }

    [Fact]
    public async Task SetOpen_Manual_Opens()
    {
        SetupExam(ExamOf(CourseWith(), Mc(1)));
        var result = await _service.SetOpenAsync(7, true, Professor);
        Assert.True(result.Exam.IsOpen);
        Assert.Equal("hidden", result.Status); // open, but students only see it once it is visible
    }

    // ---------------- questions ----------------

    [Fact]
    public async Task AddQuestion_MultipleChoice_StoresOptionsAndPosition()
    {
        SetupExam(ExamOf(CourseWith(), Mc(1, 1), Mc(2, 2)));
        ExamQuestion? added = null;
        _repo.Setup(r => r.AddQuestionAsync(It.IsAny<ExamQuestion>())).Callback<ExamQuestion>(q => added = q)
            .ReturnsAsync((ExamQuestion q) => q);

        await _service.AddQuestionAsync(7, McInput(), Professor);

        Assert.NotNull(added);
        Assert.Equal(3, added!.Position);
        Assert.Equal(1, added.CorrectOptionIndex);
        Assert.Equal(new[] { "1 ano", "2 anos", "3 anos" }, JsonSerializer.Deserialize<string[]>(added.OptionsJson!));
        Assert.Null(added.BankMatchQuizId);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public async Task AddQuestion_WrongOptionCount_Throws(int count)
    {
        SetupExam(ExamOf(CourseWith()));
        var options = Enumerable.Range(1, count).Select(i => $"op{i}").ToList();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.AddQuestionAsync(7, new ExamQuestionInput("multiple_choice", "Q?", 1, options, 0, null, false), Professor));
    }

    [Fact]
    public async Task AddQuestion_NoCorrectOption_Throws()
    {
        SetupExam(ExamOf(CourseWith()));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.AddQuestionAsync(7, new ExamQuestionInput("multiple_choice", "Q?", 1, new() { "a", "b" }, null, null, false), Professor));
    }

    [Fact]
    public async Task AddQuestion_OpenWhenSeveralAttempts_Throws()
    {
        var exam = ExamOf(CourseWith(), Mc(1));
        exam.MaxAttempts = 2;
        SetupExam(exam);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.AddQuestionAsync(7, new ExamQuestionInput("open", "Explique", 3, null, null, "cite o art. 5", false), Professor));
    }

    [Fact]
    public async Task AddQuestion_Locked_Throws()
    {
        SetupExam(ExamOf(CourseWith(), Mc(1)), hasAttempts: true);
        await Assert.ThrowsAsync<ExamLockedException>(() => _service.AddQuestionAsync(7, McInput(), Professor));
    }

    [Fact]
    public async Task AddQuestion_SimilarToBank_NotAcknowledged_ThrowsBankMatch()
    {
        SetupExam(ExamOf(CourseWith()));
        _repo.Setup(r => r.GetBankQuizzesAsync(5)).ReturnsAsync(new List<BankQuizRow>
        {
            new() { Id = 42, QuestionText = "Qual é o prazo prescricional?" },
        });

        var ex = await Assert.ThrowsAsync<ExamBankMatchException>(() =>
            _service.AddQuestionAsync(7, McInput("qual e o PRAZO prescricional"), Professor));
        Assert.Equal(42, ex.QuizId);
        _repo.Verify(r => r.AddQuestionAsync(It.IsAny<ExamQuestion>()), Times.Never);
    }

    [Fact]
    public async Task AddQuestion_SimilarToBank_Acknowledged_StoresMatch()
    {
        SetupExam(ExamOf(CourseWith()));
        _repo.Setup(r => r.GetBankQuizzesAsync(5)).ReturnsAsync(new List<BankQuizRow>
        {
            new() { Id = 42, QuestionText = "Qual é o prazo prescricional?" },
        });
        _repo.Setup(r => r.AddQuestionAsync(It.IsAny<ExamQuestion>())).ReturnsAsync((ExamQuestion q) => q);

        var q = await _service.AddQuestionAsync(7, McInput(ack: true), Professor);
        Assert.Equal(42, q.BankMatchQuizId);
    }

    [Fact]
    public async Task UpdateQuestion_SameText_DoesNotRecheckBank()
    {
        var question = Mc(1);
        question.Text = "Qual é o prazo prescricional?";
        question.BankMatchQuizId = 42;
        SetupExam(ExamOf(CourseWith(), question));
        _repo.Setup(r => r.GetBankQuizzesAsync(5)).ReturnsAsync(new List<BankQuizRow>
        {
            new() { Id = 42, QuestionText = "Qual é o prazo prescricional?" },
        });

        var q = await _service.UpdateQuestionAsync(7, 1, McInput(), Professor);
        Assert.Equal(42, q.BankMatchQuizId);
        Assert.Equal(1, q.CorrectOptionIndex);
    }

    [Fact]
    public async Task DeleteQuestion_RepacksPositionsAndHidesEmptyExam()
    {
        var exam = ExamOf(CourseWith(), Mc(1, 1));
        exam.IsVisible = true;
        SetupExam(exam);
        await _service.DeleteQuestionAsync(7, 1, Professor);
        Assert.Empty(exam.Questions);
        Assert.False(exam.IsVisible);
    }

    [Fact]
    public async Task Reorder_MissingQuestion_Throws()
    {
        SetupExam(ExamOf(CourseWith(), Mc(1, 1), Mc(2, 2)));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.ReorderQuestionsAsync(7, new() { 2 }, Professor));
    }

    [Fact]
    public async Task Reorder_Valid_SetsPositions()
    {
        SetupExam(ExamOf(CourseWith(), Mc(1, 1), Mc(2, 2)));
        var list = await _service.ReorderQuestionsAsync(7, new() { 2, 1 }, Professor);
        Assert.Equal(new[] { 2, 1 }, list.Select(q => q.Id));
    }

    [Fact]
    public async Task Import_WithoutAcknowledgement_ThrowsBankMatch()
    {
        SetupExam(ExamOf(CourseWith()));
        _repo.Setup(r => r.GetBankQuizzesAsync(5)).ReturnsAsync(new List<BankQuizRow> { new() { Id = 9, QuestionText = "X?" } });
        await Assert.ThrowsAsync<ExamBankMatchException>(() => _service.ImportFromBankAsync(7, new() { 9 }, null, false, Professor));
    }

    [Fact]
    public async Task Import_MapsOptionsAndCorrectLetter()
    {
        SetupExam(ExamOf(CourseWith(), Mc(1, 1)));
        _repo.Setup(r => r.GetBankQuizzesAsync(5)).ReturnsAsync(new List<BankQuizRow>
        {
            new() { Id = 9, QuestionText = "X?", OptionA = "a", OptionB = "b", OptionC = "c", OptionD = "d", OptionE = "e", CorrectAnswer = "d" },
        });
        List<ExamQuestion>? added = null;
        _repo.Setup(r => r.AddQuestionsAsync(It.IsAny<IEnumerable<ExamQuestion>>()))
            .Callback<IEnumerable<ExamQuestion>>(q => added = q.ToList()).Returns(Task.CompletedTask);

        await _service.ImportFromBankAsync(7, new() { 9 }, 2m, true, Professor);

        var q = Assert.Single(added!);
        Assert.Equal(3, q.CorrectOptionIndex);
        Assert.Equal(5, JsonSerializer.Deserialize<string[]>(q.OptionsJson!)!.Length);
        Assert.Equal(9, q.SourceQuizId);
        Assert.Equal(9, q.BankMatchQuizId);
        Assert.Equal(2, q.Position);
        Assert.Equal(2m, q.Points);
    }

    [Fact]
    public async Task Import_QuizOfAnotherCourse_ThrowsNotFound()
    {
        SetupExam(ExamOf(CourseWith()));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ImportFromBankAsync(7, new() { 1234 }, null, true, Professor));
    }

    // ---------------- results ----------------

    [Fact]
    public async Task GetAttempts_SummarisesIntegrityAndExpiresPastDeadline()
    {
        var course = CourseWith();
        SetupExam(ExamOf(course, Mc(1)));
        var attempt = new ExamAttempt
        {
            Id = 100, ExamId = 7, StudentId = 3, AttemptNumber = 1, Status = "in_progress",
            StartedAt = DateTime.UtcNow.AddHours(-2), DeadlineAt = DateTime.UtcNow.AddMinutes(-5),
            Student = Student,
        };
        _repo.Setup(r => r.GetAttemptsWithStudentAsync(7)).ReturnsAsync(new List<ExamAttempt> { attempt });
        _repo.Setup(r => r.GetIntegrityEventsAsync(It.IsAny<IReadOnlyCollection<int>>())).ReturnsAsync(new List<ExamIntegrityEvent>
        {
            new() { AttemptId = 100, Type = "left_page", DurationMs = 20_000 },
            new() { AttemptId = 100, Type = "left_page", DurationMs = 15_000 },
            new() { AttemptId = 100, Type = "copy_blocked" },
        });
        _repo.Setup(r => r.GetMatriculasAsync(10, It.IsAny<IReadOnlyCollection<int>>()))
            .ReturnsAsync(new Dictionary<int, string?> { [3] = "2026001" });

        var row = Assert.Single(await _service.GetAttemptsAsync(7, Professor));

        Assert.Equal("expired", row.EffectiveStatus);
        Assert.Equal("2026001", row.Matricula);
        Assert.Equal(2, row.Integrity.Summary.LeftPage);
        Assert.Equal(35, row.Integrity.Summary.LeftPageSeconds);
        Assert.True(row.Integrity.Flagged); // ≥ 30 s away
    }

    // ---------------- PINs ----------------

    private void SetupRoster(params ExamRosterRow[] rows)
    {
        _courses.Setup(r => r.GetWithDetailsAsync(5)).ReturnsAsync(CourseWith());
        _repo.Setup(r => r.GetRosterAsync(5, 10)).ReturnsAsync(rows.ToList());
    }

    [Fact]
    public async Task GeneratePins_SkipsStudentsWithPinUnlessRegenerate()
    {
        SetupRoster(
            new ExamRosterRow { StudentId = 3, Name = "A S", Email = "a@t.com" },
            new ExamRosterRow { StudentId = 8, Name = "B T", Email = "b@t.com" });
        _repo.Setup(r => r.GetPinsAsync(10, It.IsAny<IReadOnlyCollection<int>>())).ReturnsAsync(new List<StudentExamPin>
        {
            new() { Id = 1, UserId = 3, UniversityId = 10, PinHash = "old" },
        });
        List<StudentExamPin>? saved = null;
        _repo.Setup(r => r.UpsertPinsAsync(It.IsAny<IEnumerable<StudentExamPin>>()))
            .Callback<IEnumerable<StudentExamPin>>(p => saved = p.ToList()).Returns(Task.CompletedTask);

        var issued = await _service.GeneratePinsAsync(5, null, regenerate: false, sendEmail: false, Professor);

        var one = Assert.Single(issued);
        Assert.Equal(8, one.StudentId);
        Assert.Matches("^[0-9]{6}$", one.Pin);
        var row = Assert.Single(saved!);
        Assert.NotEqual(one.Pin, row.PinHash);
        Assert.True(BCrypt.Net.BCrypt.Verify(one.Pin, row.PinHash));
        _email.Verify(e => e.SendExamPinEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task GeneratePins_Regenerate_ResetsLockAndEmails()
    {
        SetupRoster(new ExamRosterRow { StudentId = 3, Name = "A S", Email = "a@t.com", LanguagePreference = "pt-br" });
        var existing = new StudentExamPin
        {
            Id = 1, UserId = 3, UniversityId = 10, PinHash = "old", FailedAttempts = 5, LockedUntil = DateTime.UtcNow.AddMinutes(10),
        };
        _repo.Setup(r => r.GetPinsAsync(10, It.IsAny<IReadOnlyCollection<int>>())).ReturnsAsync(new List<StudentExamPin> { existing });

        var issued = await _service.GeneratePinsAsync(5, new() { 3 }, regenerate: true, sendEmail: true, Professor);

        Assert.True(Assert.Single(issued).Emailed);
        Assert.Equal(0, existing.FailedAttempts);
        Assert.Null(existing.LockedUntil);
        _email.Verify(e => e.SendExamPinEmailAsync("a@t.com", "A S", issued[0].Pin, "Direito Penal", "Uni", "pt-br"), Times.Once);
        _audit.Verify(a => a.LogAsync(2, "prof", 10, "GenerateExamPins", "Course", 5, "Direito Penal",
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
    }

    [Fact]
    public async Task GeneratePins_EmailFailure_StillReturnsPin()
    {
        SetupRoster(new ExamRosterRow { StudentId = 3, Name = "A S", Email = "a@t.com" });
        _repo.Setup(r => r.GetPinsAsync(10, It.IsAny<IReadOnlyCollection<int>>())).ReturnsAsync(new List<StudentExamPin>());
        _email.Setup(e => e.SendExamPinEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).ThrowsAsync(new Exception("smtp down"));

        var issued = await _service.GeneratePinsAsync(5, null, false, true, Professor);

        Assert.False(Assert.Single(issued).Emailed);
    }

    [Fact]
    public async Task GeneratePins_StudentNotInCourse_Throws()
    {
        SetupRoster(new ExamRosterRow { StudentId = 3, Name = "A S" });
        await Assert.ThrowsAsync<ArgumentException>(() => _service.GeneratePinsAsync(5, new() { 77 }, true, false, Professor));
    }

    [Fact]
    public async Task UnlockPin_ClearsCounters()
    {
        SetupRoster(new ExamRosterRow { StudentId = 3, Name = "A S" });
        var pin = new StudentExamPin { Id = 1, UserId = 3, UniversityId = 10, PinHash = "h", FailedAttempts = 5, LockedUntil = DateTime.UtcNow.AddMinutes(5) };
        _repo.Setup(r => r.GetPinAsync(10, 3)).ReturnsAsync(pin);

        await _service.UnlockPinAsync(5, 3, Professor);

        Assert.Equal(0, pin.FailedAttempts);
        Assert.Null(pin.LockedUntil);
    }

    [Fact]
    public async Task PinRoster_ShowsActiveLockOnly()
    {
        SetupRoster(new ExamRosterRow { StudentId = 3, Name = "A S" }, new ExamRosterRow { StudentId = 8, Name = "B T" });
        _repo.Setup(r => r.GetPinsAsync(10, It.IsAny<IReadOnlyCollection<int>>())).ReturnsAsync(new List<StudentExamPin>
        {
            new() { UserId = 3, UniversityId = 10, PinHash = "h", LockedUntil = DateTime.UtcNow.AddMinutes(-1) },
        });

        var roster = await _service.GetPinRosterAsync(5, Professor);

        Assert.True(roster.First(r => r.StudentId == 3).HasPin);
        Assert.Null(roster.First(r => r.StudentId == 3).LockedUntil);
        Assert.False(roster.First(r => r.StudentId == 8).HasPin);
    }

    // ---------------- human review (phase 2) ----------------

    private ExamAttempt SetupAttempt(Exam exam, string status = "submitted", params ExamAnswer[] answers)
    {
        var attempt = new ExamAttempt
        {
            Id = 70, ExamId = exam.Id, StudentId = 3, AttemptNumber = 1, Status = status,
            StartedAt = DateTime.UtcNow.AddMinutes(-30), SubmittedAt = DateTime.UtcNow.AddMinutes(-5),
            QuestionOrderJson = JsonSerializer.Serialize(exam.Questions.Select(q => q.Id).Reverse().ToList()),
            Student = Student,
        };
        attempt.Answers.AddRange(answers);
        _repo.Setup(r => r.GetAttemptForReviewAsync(exam.Id, attempt.Id)).ReturnsAsync(attempt);
        _repo.Setup(r => r.GetIntegrityEventsAsync(It.IsAny<IReadOnlyCollection<int>>()))
            .ReturnsAsync(new List<ExamIntegrityEvent>());
        _repo.Setup(r => r.GetMatriculasAsync(It.IsAny<int>(), It.IsAny<IReadOnlyCollection<int>>()))
            .ReturnsAsync(new Dictionary<int, string?> { [3] = "M123" });
        _repo.Setup(r => r.GetUserNamesAsync(It.IsAny<IReadOnlyCollection<int>>()))
            .ReturnsAsync(new Dictionary<int, string> { [2] = "Ana Prof" });
        return attempt;
    }

    [Fact]
    public async Task GetAttemptReview_ListsQuestionsInExamOrder_IncludingBlank()
    {
        var exam = ExamOf(CourseWith(), Mc(1, 1), Open(2, 2));
        SetupExam(exam, hasAttempts: true);
        SetupAttempt(exam, "submitted", new ExamAnswer { QuestionId = 1, SelectedOptionIndex = 0, AnsweredAt = DateTime.UtcNow });

        var review = await _service.GetAttemptReviewAsync(7, 70, Professor);

        Assert.Equal(new[] { 1, 2 }, review.Items.Select(i => i.Question.Id));
        Assert.NotNull(review.Items[0].Answer);
        Assert.Null(review.Items[1].Answer);
        Assert.Equal("M123", review.Matricula);
    }

    [Fact]
    public async Task GetAttemptReview_OtherUniversity_Denied()
    {
        var exam = ExamOf(CourseWith(), Mc(1));
        SetupExam(exam, hasAttempts: true);
        SetupAttempt(exam);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.GetAttemptReviewAsync(7, 70, OtherUniProfessor));
    }

    [Fact]
    public async Task ReviewAnswer_BlankQuestion_CreatesRowAndChecksIt()
    {
        var exam = ExamOf(CourseWith(), Mc(1, 1), Open(2, 2));
        SetupExam(exam, hasAttempts: true);
        var attempt = SetupAttempt(exam);

        var item = await _service.ReviewAnswerAsync(7, 70, 2, 0m, " Faltou responder ", true, Professor);

        Assert.NotNull(item.Answer);
        Assert.Equal(0m, item.Answer!.ReviewedPoints);
        Assert.Equal("Faltou responder", item.Answer.ReviewerComment);
        Assert.NotNull(item.Answer.ReviewedAt);
        Assert.Equal(2, item.Answer.ReviewedByUserId);
        Assert.Single(attempt.Answers);
        _repo.Verify(r => r.AddAnswer(It.IsAny<ExamAnswer>()), Times.Once);
        _repo.Verify(r => r.SaveChangesAsync(), Times.Once);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2.5)]
    public async Task ReviewAnswer_PointsOutOfRange_Throws(double points)
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam, hasAttempts: true);
        SetupAttempt(exam);
        await Assert.ThrowsAsync<ArgumentException>(
            () => _service.ReviewAnswerAsync(7, 70, 2, (decimal)points, null, true, Professor));
    }

    [Fact]
    public async Task ReviewAnswer_CheckedWithoutPoints_Throws()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam, hasAttempts: true);
        SetupAttempt(exam);
        await Assert.ThrowsAsync<ArgumentException>(() => _service.ReviewAnswerAsync(7, 70, 2, null, null, true, Professor));
    }

    [Fact]
    public async Task ReviewAnswer_Unchecked_KeepsPointsButClearsCheck()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam, hasAttempts: true);
        var answer = new ExamAnswer { QuestionId = 2, TextAnswer = "x", ReviewedAt = DateTime.UtcNow, ReviewedPoints = 2 };
        SetupAttempt(exam, "submitted", answer);

        await _service.ReviewAnswerAsync(7, 70, 2, 1.5m, null, false, Professor);

        Assert.Null(answer.ReviewedAt);
        Assert.Equal(1.5m, answer.ReviewedPoints);
    }

    [Fact]
    public async Task ReviewAnswer_InProgress_Throws()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam, hasAttempts: true);
        SetupAttempt(exam, "in_progress");
        var ex = await Assert.ThrowsAsync<ExamReviewException>(
            () => _service.ReviewAnswerAsync(7, 70, 2, 1m, null, true, Professor));
        Assert.Equal("attempt_in_progress", ex.Code);
    }

    [Fact]
    public async Task ReviewAnswer_Approved_Throws()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam, hasAttempts: true);
        var attempt = SetupAttempt(exam);
        attempt.ReviewStatus = "approved";
        var ex = await Assert.ThrowsAsync<ExamReviewException>(
            () => _service.ReviewAnswerAsync(7, 70, 2, 1m, null, true, Professor));
        Assert.Equal("attempt_approved", ex.Code);
    }

    private static Course GuardedCourse()
    {
        var c = CourseWith();
        c.University!.GradingMode = "score";
        c.University.ScoreAttestedAt = DateTime.UtcNow;
        return c;
    }

    [Fact]
    public async Task ReviewAnswer_GuardedScore_OpenAnswerNeedsReadFirst()
    {
        var exam = ExamOf(GuardedCourse(), Open(2));
        SetupExam(exam, hasAttempts: true);
        SetupAttempt(exam, "submitted", new ExamAnswer { QuestionId = 2, TextAnswer = "x", SuggestedPoints = 1.5m });
        var ex = await Assert.ThrowsAsync<ExamReviewException>(
            () => _service.ReviewAnswerAsync(7, 70, 2, 2m, null, true, Professor));
        Assert.Equal("read_first", ex.Code);
    }

    [Fact]
    public async Task ReviewAnswer_GuardedScore_ReadThenTick_RecordsDecision()
    {
        var exam = ExamOf(GuardedCourse(), Open(2));
        SetupExam(exam, hasAttempts: true);
        var answer = new ExamAnswer { QuestionId = 2, TextAnswer = "x", SuggestedPoints = 1.5m };
        SetupAttempt(exam, "submitted", answer);

        await _service.ReviewAnswerAsync(7, 70, 2, null, null, false, Professor, answerRead: true);
        Assert.NotNull(answer.AnswerReadAt);
        Assert.Equal(2, answer.AnswerReadByUserId);

        await _service.ReviewAnswerAsync(7, 70, 2, 1.5m, null, true, Professor);
        Assert.Equal("accepted", answer.SuggestionDecision);

        await _service.ReviewAnswerAsync(7, 70, 2, 2m, null, true, Professor);
        Assert.Equal("changed", answer.SuggestionDecision);
    }

    [Fact]
    public async Task ReviewAnswer_CorporateScore_NoReadGate()
    {
        var course = CourseWith();
        course.University!.InstitutionType = "corporate";
        course.University.GradingMode = "score";
        var exam = ExamOf(course, Open(2));
        SetupExam(exam, hasAttempts: true);
        SetupAttempt(exam, "submitted", new ExamAnswer { QuestionId = 2, TextAnswer = "x", SuggestedPoints = 2m });
        var item = await _service.ReviewAnswerAsync(7, 70, 2, 2m, null, true, Professor);
        Assert.Equal("accepted", item.Answer!.SuggestionDecision);
    }

    [Fact]
    public async Task AssistantReport_CountsAcceptedAndChanged()
    {
        var exam = ExamOf(GuardedCourse(), Open(2, 1), Open(3, 2));
        SetupExam(exam, hasAttempts: true);
        var now = DateTime.UtcNow;
        _repo.Setup(r => r.GetAnswersOfExamAsync(7)).ReturnsAsync(new List<ExamAnswer>
        {
            new() { QuestionId = 2, SuggestedPoints = 2, ReviewedPoints = 2, ReviewedAt = now },
            new() { QuestionId = 2, SuggestedPoints = 2, ReviewedPoints = 1, ReviewedAt = now },
            new() { QuestionId = 3, SuggestedPoints = 1, ReviewedPoints = 2, ReviewedAt = now },
            new() { QuestionId = 3, SuggestedPoints = 1, ReviewedPoints = null, ReviewedAt = null }, // not decided yet
        });

        var r = await _service.GetAssistantReportAsync(7, Professor);

        Assert.Equal(3, r.Suggestions);
        Assert.Equal(1, r.Accepted);
        Assert.Equal(2, r.Changed);
        Assert.Equal(1, r.Raised);
        Assert.Equal(1, r.Lowered);
        Assert.Equal(0.67m, r.AvgAbsDifference);
        Assert.Equal(new[] { 1, 2 }, r.Questions.Select(q => q.Position));
    }

    [Fact]
    public async Task RespondAppeal_AnswersAndAudits()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam, hasAttempts: true);
        var appeal = new ExamGradeAppeal
        {
            Id = 5, AttemptId = 70, StudentId = 3, QuestionId = 2, Message = "Revisar a questão 1",
            Attempt = new ExamAttempt { Id = 70, ExamId = 7, Student = Student, QuestionOrderJson = "[]" },
        };
        _repo.Setup(r => r.GetAppealAsync(7, 5)).ReturnsAsync(appeal);
        _repo.Setup(r => r.GetMatriculasAsync(It.IsAny<int>(), It.IsAny<IReadOnlyCollection<int>>()))
            .ReturnsAsync(new Dictionary<int, string?> { [3] = "M1" });

        var view = await _service.RespondAppealAsync(7, 5, " Revisei: a nota está mantida. ", Professor);

        Assert.Equal("answered", appeal.Status);
        Assert.Equal("Revisei: a nota está mantida.", appeal.Response);
        Assert.Equal(1, view.QuestionPosition);
        _audit.Verify(a => a.LogAsync(2, "prof", 10, "RespondExamAppeal", "ExamGradeAppeal", 5, "P1",
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
        await Assert.ThrowsAsync<ArgumentException>(() => _service.RespondAppealAsync(7, 5, "  ", Professor));
    }

    [Fact]
    public async Task RespondAppeal_EmailsTheStudent_WithoutTheReply_AndNeverFailsOnEmail()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam, hasAttempts: true);
        var appeal = new ExamGradeAppeal
        {
            Id = 5, AttemptId = 70, StudentId = 3, Message = "Revisar",
            Attempt = new ExamAttempt { Id = 70, ExamId = 7, Student = Student, QuestionOrderJson = "[]" },
        };
        _repo.Setup(r => r.GetAppealAsync(7, 5)).ReturnsAsync(appeal);
        _repo.Setup(r => r.GetMatriculasAsync(It.IsAny<int>(), It.IsAny<IReadOnlyCollection<int>>()))
            .ReturnsAsync(new Dictionary<int, string?>());

        await _service.RespondAppealAsync(7, 5, "Nota mantida.", Professor);
        _email.Verify(e => e.SendExamAppealAnsweredEmailAsync("stu@t.com", "A S", "P1", "Direito Penal", "Uni", "pt-br"), Times.Once);

        // A mail outage never blocks the professor's answer.
        _email.Setup(e => e.SendExamAppealAnsweredEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).ThrowsAsync(new Exception("smtp down"));
        var view = await _service.RespondAppealAsync(7, 5, "Nota revista.", Professor);
        Assert.Equal("Nota revista.", appeal.Response);
        Assert.NotNull(view);
    }

    [Fact]
    public async Task Approve_MissingChecks_RefusesWithCount()
    {
        var exam = ExamOf(CourseWith(), Mc(1, 1), Open(2, 2));
        SetupExam(exam, hasAttempts: true);
        SetupAttempt(exam, "submitted",
            new ExamAnswer { QuestionId = 1, SelectedOptionIndex = 0, ReviewedPoints = 1, ReviewedAt = DateTime.UtcNow });

        var ex = await Assert.ThrowsAsync<ExamReviewException>(() => _service.ApproveAttemptAsync(7, 70, null, Professor));
        Assert.Equal("review_incomplete", ex.Code);
        Assert.Equal(1, ex.Missing);
    }

    [Fact]
    public async Task Approve_AllChecked_SumsProfessorPointsAndAudits()
    {
        var exam = ExamOf(CourseWith(), Mc(1, 1), Open(2, 2));
        SetupExam(exam, hasAttempts: true);
        var attempt = SetupAttempt(exam, "expired",
            new ExamAnswer { QuestionId = 1, SelectedOptionIndex = 1, AutoPoints = 0, ReviewedPoints = 1, ReviewedAt = DateTime.UtcNow },
            new ExamAnswer { QuestionId = 2, TextAnswer = "x", ReviewedPoints = 1.5m, ReviewedAt = DateTime.UtcNow,
                AnswerReadAt = DateTime.UtcNow, AnswerReadByUserId = 2 });

        var review = await _service.ApproveAttemptAsync(7, 70, " Bom trabalho ", Professor);

        Assert.Equal("approved", attempt.ReviewStatus);
        Assert.Equal(2.5m, attempt.FinalScore);
        Assert.Equal(3m, attempt.MaxScore);
        Assert.Equal("Bom trabalho", attempt.ReviewerComment);
        Assert.Equal(2, attempt.ApprovedByUserId);
        Assert.Null(attempt.ReleasedAt);
        Assert.Equal("Ana Prof", review.ApprovedByName);
        _audit.Verify(a => a.LogAsync(2, "prof", 10, "ApproveExamAttempt", "ExamAttempt", 70, "P1",
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
    }

    [Fact]
    public async Task Reopen_ReleasedAttempt_HidesGradeAgain()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam, hasAttempts: true);
        var attempt = SetupAttempt(exam);
        attempt.ReviewStatus = "approved";
        attempt.ApprovedAt = DateTime.UtcNow;
        attempt.ReleasedAt = DateTime.UtcNow;

        await _service.ReopenAttemptAsync(7, 70, Professor);

        Assert.Equal("pending", attempt.ReviewStatus);
        Assert.Null(attempt.ReleasedAt);
        Assert.Null(attempt.ApprovedAt);        // The institution's system / LMS gradebook are told the grade left.
        _deliveries.Verify(d => d.EnqueueAsync(exam, It.Is<IReadOnlyCollection<ExamAttempt>>(l => l.Single() == attempt),
            "withdrawn"), Times.Once);
    }

    [Fact]
    public async Task Release_OnlyApprovedAndUnreleased()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam, hasAttempts: true);
        var approved = new ExamAttempt { Id = 1, ExamId = 7, ReviewStatus = "approved", QuestionOrderJson = "[]" };
        var pending = new ExamAttempt { Id = 2, ExamId = 7, ReviewStatus = "pending", QuestionOrderJson = "[]" };
        var already = new ExamAttempt { Id = 3, ExamId = 7, ReviewStatus = "approved", ReleasedAt = DateTime.UtcNow.AddDays(-1), QuestionOrderJson = "[]" };
        _repo.Setup(r => r.GetAttemptsWithStudentAsync(7)).ReturnsAsync(new List<ExamAttempt> { approved, pending, already });

        var released = await _service.ReleaseAsync(7, null, Professor);

        Assert.Equal(1, released);
        Assert.NotNull(approved.ReleasedAt);
        Assert.Null(pending.ReleasedAt);        _deliveries.Verify(d => d.EnqueueAsync(exam, It.Is<IReadOnlyCollection<ExamAttempt>>(l => l.Single() == approved),
            "released"), Times.Once);
    }

    [Fact]
    public async Task Release_NamedPendingAttempt_Refused()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam, hasAttempts: true);
        _repo.Setup(r => r.GetAttemptsWithStudentAsync(7)).ReturnsAsync(new List<ExamAttempt>
        {
            new() { Id = 2, ExamId = 7, ReviewStatus = "pending", QuestionOrderJson = "[]" },
        });
        var ex = await Assert.ThrowsAsync<ExamReviewException>(() => _service.ReleaseAsync(7, new List<int> { 2 }, Professor));
        Assert.Equal("attempt_not_approved", ex.Code);
    }

    [Fact]
    public void NewPin_IsSixDigits()
    {
        for (var i = 0; i < 200; i++) Assert.Matches("^[0-9]{6}$", ExamService.NewPin());
    }
    // ---------------- CNE/CP 1/2026 review (2026-12-09) ----------------

    private static readonly User SecondProfessor = new()
    {
        UserId = 5, Username = "prof2", Email = "p2@t.com", FirstName = "Bia", LastName = "Prof",
        UserType = "professor", UniversityId = 10,
    };

    [Fact]
    public async Task ReadFirst_AppliesAtMecInstitution_InFeedbackModeToo()
    {
        var exam = ExamOf(CourseWith(), Open(2)); // university, feedback mode
        SetupExam(exam, hasAttempts: true);
        SetupAttempt(exam, "submitted", new ExamAnswer { QuestionId = 2, TextAnswer = "Resposta" });

        var ex = await Assert.ThrowsAsync<ExamReviewException>(
            () => _service.ReviewAnswerAsync(7, 70, 2, 2, null, true, Professor));
        Assert.Equal("read_first", ex.Code);

        var item = await _service.ReviewAnswerAsync(7, 70, 2, 2, null, true, Professor, answerRead: true);
        Assert.True(item.ReadRequired);
        Assert.True(item.ReadByMe);
    }

    [Fact]
    public async Task ReadFirst_IsPerReviewer()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam, hasAttempts: true);
        var answer = new ExamAnswer { QuestionId = 2, TextAnswer = "Resposta", AnswerReadAt = DateTime.UtcNow, AnswerReadByUserId = 2 };
        SetupAttempt(exam, "submitted", answer);

        // Professor 2 read it; professor 5 can't confirm on that read.
        var ex = await Assert.ThrowsAsync<ExamReviewException>(
            () => _service.ReviewAnswerAsync(7, 70, 2, 2, null, true, SecondProfessor));
        Assert.Equal("read_first", ex.Code);

        // Reading it themselves marks it read for them.
        var item = await _service.ReviewAnswerAsync(7, 70, 2, 2, null, true, SecondProfessor, answerRead: true);
        Assert.True(item.ReadByMe);
        Assert.Equal(5, answer.AnswerReadByUserId);
    }

    [Fact]
    public async Task ReadFirst_NotForCorporateOrBlankAnswers()
    {
        var corporate = CourseWith();
        corporate.University!.InstitutionType = "corporate";
        var exam = ExamOf(corporate, Open(2));
        SetupExam(exam, hasAttempts: true);
        SetupAttempt(exam, "submitted", new ExamAnswer { QuestionId = 2, TextAnswer = "Resposta" });
        var item = await _service.ReviewAnswerAsync(7, 70, 2, 2, null, true, Professor);
        Assert.False(item.ReadRequired);
    }

    [Fact]
    public async Task Approve_RefusesUnreadOpenAnswerAtMecInstitution()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam, hasAttempts: true);
        SetupAttempt(exam, "submitted",
            new ExamAnswer { QuestionId = 2, TextAnswer = "x", ReviewedPoints = 1, ReviewedAt = DateTime.UtcNow });

        var ex = await Assert.ThrowsAsync<ExamReviewException>(() => _service.ApproveAttemptAsync(7, 70, null, Professor));
        Assert.Equal("read_first", ex.Code);
    }

    [Fact]
    public async Task ReviewAnswer_IsAuditLogged()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam, hasAttempts: true);
        SetupAttempt(exam, "submitted", new ExamAnswer { QuestionId = 2, TextAnswer = "Resposta" });

        await _service.ReviewAnswerAsync(7, 70, 2, 1.5m, null, true, Professor, answerRead: true);

        _audit.Verify(a => a.LogAsync(2, "prof", 10, "ReviewExamAnswer", "ExamAttempt", 70, "P1",
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
    }

    [Fact]
    public async Task Professor_OnlyAssignedCourses_UnlessInstitutionAdmin()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam);
        _professorCourses.Setup(p => p.IsProfessorAssignedToCourseAsync(2, 5)).ReturnsAsync(false);
        _users.Setup(u => u.GetByIdAsync(2)).ReturnsAsync(new User
        {
            UserId = 2, Username = "prof", Email = "prof@t.com", FirstName = "Ana", LastName = "Prof",
            UserType = "professor", UniversityId = 10, IsAdmin = false,
        });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.GetGradebookAsync(7, Professor));

        _users.Setup(u => u.GetByIdAsync(2)).ReturnsAsync(new User
        {
            UserId = 2, Username = "prof", Email = "prof@t.com", FirstName = "Ana", LastName = "Prof",
            UserType = "professor", UniversityId = 10, IsAdmin = true,
        });
        _repo.Setup(r => r.GetAttemptsWithStudentAsync(7)).ReturnsAsync(new List<ExamAttempt>());
        _repo.Setup(r => r.GetAnswersOfExamAsync(7)).ReturnsAsync(new List<ExamAnswer>());
        _repo.Setup(r => r.GetIntegrityEventsAsync(It.IsAny<IReadOnlyCollection<int>>())).ReturnsAsync(new List<ExamIntegrityEvent>());
        _repo.Setup(r => r.GetMatriculasAsync(10, It.IsAny<IReadOnlyCollection<int>>())).ReturnsAsync(new Dictionary<int, string?>());
        var book = await _service.GetGradebookAsync(7, Professor);
        Assert.Empty(book.Rows);
    }

    [Fact]
    public async Task Gradebook_OnlyConfirmedPointsOfOpenAnswers()
    {
        var exam = ExamOf(CourseWith(), Mc(1, 1), Open(2, 2), Open(3, 3));
        SetupExam(exam, hasAttempts: true);
        var attempt = new ExamAttempt { Id = 70, ExamId = 7, StudentId = 3, AttemptNumber = 1, Status = "submitted",
            ReviewStatus = "pending", QuestionOrderJson = "[]" };
        _repo.Setup(r => r.GetAttemptsWithStudentAsync(7)).ReturnsAsync(new List<ExamAttempt> { attempt });
        _repo.Setup(r => r.GetAnswersOfExamAsync(7)).ReturnsAsync(new List<ExamAnswer>
        {
            new() { AttemptId = 70, QuestionId = 1, AutoPoints = 1 },
            new() { AttemptId = 70, QuestionId = 2, TextAnswer = "a", ReviewedPoints = 2, ReviewedAt = DateTime.UtcNow },
            new() { AttemptId = 70, QuestionId = 3, TextAnswer = "b", ReviewedPoints = 2 }, // draft, e.g. a prefilled suggestion
        });
        _repo.Setup(r => r.GetIntegrityEventsAsync(It.IsAny<IReadOnlyCollection<int>>())).ReturnsAsync(new List<ExamIntegrityEvent>());
        _repo.Setup(r => r.GetMatriculasAsync(10, It.IsAny<IReadOnlyCollection<int>>())).ReturnsAsync(new Dictionary<int, string?>());

        var row = Assert.Single((await _service.GetGradebookAsync(7, Professor)).Rows);

        Assert.Equal(1m, row.QuestionPoints[1]);
        Assert.Equal(2m, row.QuestionPoints[2]);
        Assert.Null(row.QuestionPoints[3]);
        Assert.Null(row.Score);
    }

    [Fact]
    public async Task QuestionChanges_AreAuditLogged()
    {
        var exam = ExamOf(CourseWith(), Open(2));
        SetupExam(exam);
        _repo.Setup(r => r.AddQuestionAsync(It.IsAny<ExamQuestion>())).ReturnsAsync((ExamQuestion q) => { q.Id = 9; return q; });

        await _service.AddQuestionAsync(7, McInput(), Professor);
        await _service.DeleteQuestionAsync(7, 2, Professor);

        _audit.Verify(a => a.LogAsync(2, "prof", 10, "AddExamQuestion", "ExamQuestion", 9, "P1",
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
        _audit.Verify(a => a.LogAsync(2, "prof", 10, "DeleteExamQuestion", "ExamQuestion", 2, "P1",
            It.IsAny<Dictionary<string, (object?, object?)>>()), Times.Once);
    }

    [Fact]
    public void AiExtensionAlone_IsNotFlagged()
    {
        Assert.False(ExamRules.IsFlagged(new IntegritySummary { AiExtension = 1 }));
        Assert.True(ExamRules.IsFlagged(new IntegritySummary { Paste = 1 }));
    }
}

public class ExamRulesTests
{
    private static Exam Exam(string mode = "schedule") => new() { Title = "P", AvailabilityMode = mode, IsVisible = true };

    [Fact]
    public void Status_HiddenOrDeleted()
    {
        var e = Exam();
        e.IsVisible = false;
        Assert.Equal("hidden", ExamRules.Status(e, DateTime.UtcNow));
        e.IsVisible = true;
        e.DeletedAt = DateTime.UtcNow;
        Assert.Equal("hidden", ExamRules.Status(e, DateTime.UtcNow));
    }

    [Fact]
    public void Status_ScheduleWindow()
    {
        var now = DateTime.UtcNow;
        var e = Exam();
        e.OpensAt = now.AddHours(1);
        e.ClosesAt = now.AddHours(2);
        Assert.Equal("upcoming", ExamRules.Status(e, now));
        Assert.Equal("open", ExamRules.Status(e, now.AddHours(1)));
        Assert.Equal("closed", ExamRules.Status(e, now.AddHours(2)));
    }

    [Fact]
    public void Status_Manual()
    {
        var e = Exam("manual");
        Assert.Equal("upcoming", ExamRules.Status(e, DateTime.UtcNow));
        e.IsOpen = true;
        Assert.Equal("open", ExamRules.Status(e, DateTime.UtcNow));
        e.IsOpen = false;
        e.ClosedAt = DateTime.UtcNow;
        Assert.Equal("closed", ExamRules.Status(e, DateTime.UtcNow));
    }

    [Theory]
    [InlineData("Qual é o prazo prescricional?", "qual e o prazo prescricional", true)]
    [InlineData("Explique a teoria do domínio do fato no direito penal brasileiro",
        "Prova: explique a teoria do domínio do fato no direito penal brasileiro com exemplos", true)]
    [InlineData("O que é dolo eventual?", "O que é culpa consciente?", false)]
    [InlineData("", "algo", false)]
    public void IsSimilar(string a, string b, bool expected)
        => Assert.Equal(expected, ExamRules.IsSimilar(a, b));

    [Fact]
    public void EffectiveAttemptStatus_PastDeadline_IsExpired()
    {
        var a = new ExamAttempt { Status = "in_progress", DeadlineAt = DateTime.UtcNow.AddSeconds(-1) };
        Assert.Equal("expired", ExamRules.EffectiveAttemptStatus(a, DateTime.UtcNow));
        a.DeadlineAt = null;
        Assert.Equal("in_progress", ExamRules.EffectiveAttemptStatus(a, DateTime.UtcNow));
    }

}
