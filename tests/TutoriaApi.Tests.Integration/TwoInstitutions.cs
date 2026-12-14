using Microsoft.Extensions.DependencyInjection;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;
using TutoriaApi.Infrastructure.Data;
using FileEntity = TutoriaApi.Core.Entities.File;

namespace TutoriaApi.Tests.Integration;

/// <summary>Everything one institution owns, with ids as the database assigned them.</summary>
public sealed class Institution
{
    public required string Marker { get; init; }
    public int UniversityId { get; set; }
    public int ManagerId { get; set; }
    public int ProfessorId { get; set; }
    public int AdminProfessorId { get; set; }
    public int AgentFileId { get; set; }
    public int StudentId { get; set; }
    public int CourseId { get; set; }
    public int ModuleId { get; set; }
    public int FileId { get; set; }
    public int TokenId { get; set; }
    public int ExamId { get; set; }
    public int QuestionId { get; set; }
    public int AttemptId { get; set; }
    public int AppealId { get; set; }
    public int AssignmentId { get; set; }
    public int CourseEventId { get; set; }
    public int MajorId { get; set; }
    public int SemesterId { get; set; }
    public int LtiRegistrationId { get; set; }
    public int ApiKeyId { get; set; }
    public int SubscriptionId { get; set; }
    public int CalendarJobId { get; set; }
    public int GradingJobId { get; set; }
    public int QuizJobId { get; set; }
    public int AgentId { get; set; }
    public string ManagerToken { get; set; } = "";
    public string ProfessorToken { get; set; } = "";
    public string AdminProfessorToken { get; set; } = "";
}

/// <summary>
/// Two institutions (A and B), each with a manager, a professor assigned to its discipline, a student,
/// a module with material and an access key, an exam with a submitted attempt and an open appeal, a
/// task, a calendar event and the per-institution settings. Every name of B carries "ZZB", so a
/// response that leaks B's data is easy to spot.
/// </summary>
public sealed class TwoInstitutions
{
    public required Institution A { get; init; }
    public required Institution B { get; init; }
    public int SuperAdminId { get; init; }
    public string SuperAdminToken { get; init; } = "";

    public static async Task<TwoInstitutions> SeedAsync(TutoriaDbContext db, IServiceProvider services)
    {
        db.ApiClients.Add(new ApiClient
        {
            ClientId = ClientId, HashedSecret = BCrypt.Net.BCrypt.HashPassword(ClientSecret, 4), Name = "IT client",
            Scopes = "[\"api.read\",\"api.write\"]",
        });

        var plan = new Plan { Name = "IT plan", Slug = "it-plan", IsActive = true, MaxCourses = 100, MaxModules = 100 };
        db.Plans.Add(plan);
        await db.SaveChangesAsync();

        var a = await SeedInstitutionAsync(db, "ZZA", plan.Id);
        var b = await SeedInstitutionAsync(db, "ZZB", plan.Id);

        var root = new User
        {
            Username = "it-root", Email = "it-root@tutoria.test", FirstName = "Root", LastName = "IT",
            UserType = "super_admin", IsActive = true, HashedPassword = BCrypt.Net.BCrypt.HashPassword("Root-Passw0rd!"),
        };
        db.Users.Add(root);
        await db.SaveChangesAsync();

        var tokens = services.GetRequiredService<IUserTokenService>();
        foreach (var inst in new[] { a, b })
        {
            inst.ManagerToken = (await tokens.IssueAsync((await db.Users.FindAsync(inst.ManagerId))!)).AccessToken;
            inst.ProfessorToken = (await tokens.IssueAsync((await db.Users.FindAsync(inst.ProfessorId))!)).AccessToken;
            inst.AdminProfessorToken = (await tokens.IssueAsync((await db.Users.FindAsync(inst.AdminProfessorId))!)).AccessToken;
        }

        return new TwoInstitutions
        {
            A = a,
            B = b,
            SuperAdminId = root.UserId,
            SuperAdminToken = (await tokens.IssueAsync(root)).AccessToken,
        };
    }

    public const string StaffPassword = "Staff-Passw0rd!";
    public const string ClientId = "it-client";
    public const string ClientSecret = "it-client-secret";

    /// <summary>A fresh active staff user of the institution with <see cref="StaffPassword"/>.</summary>
    public static async Task<User> AddStaffAsync(TutoriaDbContext db, Institution inst, string type)
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var user = new User
        {
            Username = $"{inst.Marker.ToLowerInvariant()}-{type}-{tag}", Email = $"{type}-{tag}@{inst.Marker.ToLowerInvariant()}.test",
            FirstName = $"Pessoa {inst.Marker}", LastName = tag, UserType = type, UniversityId = inst.UniversityId,
            IsActive = true, IsAdmin = false, HashedPassword = BCrypt.Net.BCrypt.HashPassword(StaffPassword, 4),
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.UserUniversities.Add(new UserUniversity { UserId = user.UserId, UniversityId = inst.UniversityId });
        await db.SaveChangesAsync();
        return user;
    }

    private static async Task<Institution> SeedInstitutionAsync(TutoriaDbContext db, string marker, int planId)
    {
        var lower = marker.ToLowerInvariant();
        var now = DateTime.UtcNow;
        var inst = new Institution { Marker = marker };

        var uni = new University
        {
            Name = $"Universidade {marker}", Code = $"U{marker}", HasExams = true, HasAssignments = true,
            HasAIQuizzes = true, ContactEmail = $"contato@{lower}.test",
        };
        db.Universities.Add(uni);
        await db.SaveChangesAsync();
        inst.UniversityId = uni.Id;

        var hash = BCrypt.Net.BCrypt.HashPassword(StaffPassword, 4);
        User Person(string type, string first, bool isAdmin = false) => new()
        {
            Username = $"{lower}-{type}{(isAdmin ? "-admin" : "")}", Email = $"{type}{(isAdmin ? "-admin" : "")}@{lower}.test", FirstName = $"{first} {marker}",
            LastName = "Teste", UserType = type, UniversityId = uni.Id, IsActive = true, IsAdmin = isAdmin,
            HashedPassword = type == "student" ? null : hash, ExternalId = $"{marker}-{type}{(isAdmin ? "-admin" : "")}",
        };
        var manager = Person("manager", "Gestora");
        var professor = Person("professor", "Professor");
        var student = Person("student", "Aluno");
        var adminProfessor = Person("professor", "Coordenadora", isAdmin: true);
        db.Users.AddRange(manager, professor, student, adminProfessor);
        await db.SaveChangesAsync();
        inst.ManagerId = manager.UserId;
        inst.ProfessorId = professor.UserId;
        inst.StudentId = student.UserId;
        inst.AdminProfessorId = adminProfessor.UserId;
        foreach (var u in new[] { manager, professor, student, adminProfessor })
            db.UserUniversities.Add(new UserUniversity { UserId = u.UserId, UniversityId = uni.Id, ExternalId = u.ExternalId });

        var course = new Course { Name = $"Curso {marker}", Code = $"C{marker}", UniversityId = uni.Id };
        db.Courses.Add(course);
        await db.SaveChangesAsync();
        inst.CourseId = course.Id;
        db.ProfessorCourses.Add(new ProfessorCourse { ProfessorId = professor.UserId, CourseId = course.Id });
        db.StudentCourses.Add(new StudentCourse { StudentId = student.UserId, CourseId = course.Id });

        var module = new Module
        {
            Name = $"Modulo {marker}", Code = $"M{marker}", SystemPrompt = $"Instrucoes {marker}", CourseId = course.Id,
        };
        db.Modules.Add(module);
        await db.SaveChangesAsync();
        inst.ModuleId = module.Id;

        var file = new FileEntity
        {
            Name = $"Material {marker}.pdf", FileType = "pdf", FileName = $"material-{lower}.pdf", ModuleId = module.Id,
            BlobPath = $"modules/{module.Id}/material-{lower}.pdf", ProcessingStatus = "ready",
        };
        var token = new ModuleAccessToken
        {
            Token = $"tok-{lower}-{Guid.NewGuid():N}", Name = $"Chave {marker}", ModuleId = module.Id,
            CreatedByProfessorId = professor.UserId,
        };
        db.Files.Add(file);
        db.ModuleAccessTokens.Add(token);

        var exam = new Exam
        {
            CourseId = course.Id, ModuleId = module.Id, Title = $"Prova {marker}", CreatedByUserId = professor.UserId,
            IsVisible = true, AvailabilityMode = ExamRules.ModeSchedule, OpensAt = now.AddDays(1), ClosesAt = now.AddDays(2),
        };
        db.Exams.Add(exam);
        await db.SaveChangesAsync();
        inst.FileId = file.Id;
        inst.TokenId = token.Id;
        inst.ExamId = exam.Id;

        var question = new ExamQuestion { ExamId = exam.Id, Position = 1, Type = ExamRules.TypeOpen, Text = $"Pergunta {marker}", Points = 10 };
        db.ExamQuestions.Add(question);
        await db.SaveChangesAsync();
        inst.QuestionId = question.Id;

        var attempt = new ExamAttempt
        {
            ExamId = exam.Id, StudentId = student.UserId, AttemptNumber = 1, Status = ExamRules.AttemptSubmitted,
            StartedAt = now.AddHours(-2), SubmittedAt = now.AddHours(-1), QuestionOrderJson = $"[{question.Id}]",
        };
        db.ExamAttempts.Add(attempt);
        await db.SaveChangesAsync();
        inst.AttemptId = attempt.Id;
        db.ExamAnswers.Add(new ExamAnswer { AttemptId = attempt.Id, QuestionId = question.Id, TextAnswer = $"Resposta {marker}", AnsweredAt = now.AddHours(-1) });
        var appeal = new ExamGradeAppeal { AttemptId = attempt.Id, StudentId = student.UserId, Message = $"Contestacao {marker}", CreatedAt = now };
        db.ExamGradeAppeals.Add(appeal);

        var assignment = new Assignment
        {
            CourseId = course.Id, Title = $"Tarefa {marker}", DueDate = now.AddDays(3), IsPublished = true,
            S3Key = $"assignments/{lower}.pdf", OriginalFileName = $"tarefa-{lower}.pdf", ContentType = "application/pdf",
            CreatedByUserId = professor.UserId,
        };
        db.Assignments.Add(assignment);
        await db.SaveChangesAsync();
        inst.AppealId = appeal.Id;
        inst.AssignmentId = assignment.Id;

        var ev = new CourseEvent
        {
            CourseId = course.Id, Title = $"Evento {marker}", EventType = "class", StartsAtUtc = now.AddDays(4),
            CreatedByUserId = professor.UserId,
        };
        var major = new Major { UniversityId = uni.Id, Name = $"Curso superior {marker}" };
        var semester = new Semester { UniversityId = uni.Id, Label = $"2027.1 {marker}", StartsAtUtc = now.AddDays(-10), EndsAtUtc = now.AddDays(100) };
        var lti = new LtiRegistration
        {
            UniversityId = uni.Id, Issuer = $"https://lms.{lower}.test", ClientId = $"client-{lower}",
            AuthLoginUrl = $"https://lms.{lower}.test/auth", AuthTokenUrl = $"https://lms.{lower}.test/token",
            KeySetUrl = $"https://lms.{lower}.test/jwks",
        };
        var apiKey = new UniversityApiKey { UniversityId = uni.Id, Name = $"Chave API {marker}", KeyHash = $"hash-{lower}", KeyPrefix = $"tgk_{lower}" };
        var subscription = new Subscription { UniversityId = uni.Id, PlanId = planId, Status = "active" };
        var calendarJob = new CalendarImportJob { CourseId = course.Id, Status = "completed", CreatedByUserId = professor.UserId };
        var gradingJob = new GradingJob { CourseId = course.Id, Status = "completed" };
        var quizJob = new QuizUploadJob { CourseId = course.Id, Status = "completed" };
        var agent = new ProfessorAgent { ProfessorId = professor.UserId, UniversityId = uni.Id, Name = $"Agente {marker}" };
        db.CourseEvents.Add(ev);
        db.Majors.Add(major);
        db.Semesters.Add(semester);
        db.LtiRegistrations.Add(lti);
        db.UniversityApiKeys.Add(apiKey);
        db.Subscriptions.Add(subscription);
        db.CalendarImportJobs.Add(calendarJob);
        db.GradingJobs.Add(gradingJob);
        db.QuizUploadJobs.Add(quizJob);
        db.ProfessorAgents.Add(agent);
        await db.SaveChangesAsync();

        inst.CourseEventId = ev.Id;
        inst.MajorId = major.Id;
        inst.SemesterId = semester.Id;
        inst.LtiRegistrationId = lti.Id;
        inst.ApiKeyId = apiKey.Id;
        inst.SubscriptionId = subscription.Id;
        inst.CalendarJobId = calendarJob.Id;
        inst.GradingJobId = gradingJob.Id;
        inst.QuizJobId = quizJob.Id;
        inst.AgentId = agent.Id;

        var agentFile = new FileEntity
        {
            Name = $"Material do agente {marker}.pdf", FileType = "pdf", FileName = $"agente-{lower}.pdf",
            ProfessorAgentId = agent.Id, BlobPath = $"professor-agents/{agent.Id}/agente-{lower}.pdf",
        };
        db.Files.Add(agentFile);
        await db.SaveChangesAsync();
        inst.AgentFileId = agentFile.Id;
        return inst;
    }
}
