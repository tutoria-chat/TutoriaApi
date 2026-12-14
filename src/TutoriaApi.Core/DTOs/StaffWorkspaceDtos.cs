using System.Text.Json.Serialization;

namespace TutoriaApi.Core.DTOs;

// ─── Read models filled by IStaffWorkspaceRepository ─────────────────────────

/// <summary>One discipline of the staff home with its counts (one grouped query).</summary>
public class StaffCourseRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public int UniversityId { get; set; }
    public string UniversityName { get; set; } = "";
    public DateTime? DeactivatedAt { get; set; }
    public int ModulesCount { get; set; }
    public int StudentsCount { get; set; }
    public int FilesCount { get; set; }
    public int ActiveKeysCount { get; set; }
    public bool HasLtiLink { get; set; }
    public bool HasAssistantInstructions { get; set; }
}

/// <summary>A dated item of a discipline: assignment due date, exam window edge or calendar event.</summary>
public class StaffDeadlineRow
{
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public int CourseId { get; set; }
    public string CourseName { get; set; } = "";
    public DateTime At { get; set; }
    public int? ExamId { get; set; }
    public int? AssignmentId { get; set; }
}

/// <summary>Something waiting for a person's correction: an exam attempt to review or an open grade appeal.</summary>
public class StaffCorrectionRow
{
    public string Kind { get; set; } = "";
    public int ExamId { get; set; }
    public string ExamTitle { get; set; } = "";
    public int CourseId { get; set; }
    public string CourseName { get; set; } = "";
    public int AttemptId { get; set; }
    public int? AppealId { get; set; }
    public int StudentId { get; set; }
    public string StudentFirstName { get; set; } = "";
    public string StudentLastName { get; set; } = "";
    public DateTime SubmittedAt { get; set; }
    public string? QuestionOrderJson { get; set; }
    public int ExamQuestionCount { get; set; }
    public int ReviewedCount { get; set; }
}

// ─── Responses of api/staff (camelCase JSON) ─────────────────────────────────

public static class StaffItemKinds
{
    public const string Assignment = "assignment";
    public const string ExamOpens = "exam_opens";
    public const string ExamCloses = "exam_closes";
    public const string Event = "event";

    public const string ExamAttempt = "exam_attempt";
    public const string Appeal = "appeal";
}

public class StaffHomeResponse
{
    public List<StaffHomeCourse> Courses { get; set; } = new();
    public List<StaffCorrectionItem> PendingReviews { get; set; } = new();
    public int PendingReviewsTotal { get; set; }
    public List<StaffUpcomingItem> Upcoming { get; set; } = new();
}

public class StaffHomeCourse
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public int UniversityId { get; set; }
    public string UniversityName { get; set; } = "";
    public DateTime? DeactivatedAt { get; set; }
    public int ModulesCount { get; set; }
    public int StudentsCount { get; set; }
    public int FilesCount { get; set; }
    public int ActiveKeysCount { get; set; }
    public bool HasLtiLink { get; set; }
    public bool HasAssistantInstructions { get; set; }
    public int PendingReviews { get; set; }
    public StaffNextDeadline? NextDeadline { get; set; }
    public StaffCourseSetup Setup { get; set; } = new();
}

public class StaffNextDeadline
{
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime At { get; set; }
}

public class StaffCourseSetup
{
    public bool HasModules { get; set; }
    public bool HasMaterial { get; set; }
    public bool HasAssistantInstructions { get; set; }
    public bool HasStudents { get; set; }
    public bool HasAccess { get; set; }
}

public class StaffUpcomingItem
{
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public int CourseId { get; set; }
    public string CourseName { get; set; } = "";
    public DateTime At { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ExamId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AssignmentId { get; set; }
}

public class StaffCorrectionItem
{
    public string Kind { get; set; } = "";
    public int ExamId { get; set; }
    public string ExamTitle { get; set; } = "";
    public int CourseId { get; set; }
    public string CourseName { get; set; } = "";
    public int AttemptId { get; set; }
    public int? AppealId { get; set; }
    public string StudentName { get; set; } = "";
    public string? Matricula { get; set; }
    public DateTime SubmittedAt { get; set; }
    public int ReviewedCount { get; set; }
    public int QuestionCount { get; set; }
}

public class StaffCorrectionsResponse
{
    public List<StaffCorrectionItem> Items { get; set; } = new();
    public int Total { get; set; }
    public int Page { get; set; }
    public int Size { get; set; }
    public StaffCorrectionCounts Counts { get; set; } = new();
}

public class StaffCorrectionCounts
{
    public int ExamAttempts { get; set; }
    public int Appeals { get; set; }
}
