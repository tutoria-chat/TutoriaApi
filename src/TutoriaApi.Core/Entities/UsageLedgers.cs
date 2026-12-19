using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Core.Entities;

/// <summary>
/// Tutor messages of one student in one calendar month (Brasília). Written by tutoria-api in both
/// pricing modes (usage data); enforced only for Licensed contracts. Survives the 90-day chat purge.
/// </summary>
public class StudentMonthlyChatUsage : ITenantScoped
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public int UniversityId { get; set; }
    /// <summary>First day of the month, Brasília calendar.</summary>
    public DateOnly Month { get; set; }
    public int Messages { get; set; }
    public DateTime FirstMessageAt { get; set; }
    public DateTime LastMessageAt { get; set; }
}

public static class CorrectionSources
{
    public const string Moodle = "moodle";
    public const string Dashboard = "dashboard";
    public const string Provas = "provas";
}

/// <summary>
/// One correction = one student's whole test (a Moodle quiz attempt or a Provas attempt). It takes one
/// unit of the institution's balance at its first AI analysis; batches and re-grades stay inside it.
/// Recorded in both modes; the balance is enforced only for Licensed contracts. Unique per test.
/// </summary>
public class CorrectionLedger : ITenantScoped
{
    public long Id { get; set; }
    public int UniversityId { get; set; }
    /// <summary>Active contract when the test was first analysed (null: no contract).</summary>
    public int? ContractId { get; set; }
    /// <summary><see cref="CorrectionSources"/>.</summary>
    public string Source { get; set; } = CorrectionSources.Moodle;
    /// <summary>The quiz or exam: "course:{id}/quiz:{cmid}" (Moodle/dashboard) or "exam:{id}" (Provas).</summary>
    public string QuizOrExamKey { get; set; } = string.Empty;
    /// <summary>The student's test: "attempt:{Moodle attempt id}", "student:{id}" (dashboard file without attempt
    /// ids) or "attempt:{Provas attempt id}".</summary>
    public string AttemptKey { get; set; } = string.Empty;
    /// <summary>Student name as the grading request gave it, to find the test in the dashboard (staff only).</summary>
    public string? StudentLabel { get; set; }
    /// <summary>Analyses of the test: the highest number of times any one of its answers was analysed since the last reset.</summary>
    public int Analyses { get; set; }
    /// <summary>0 or 1: the unit taken from the balance at the first analysis (never more for the same test).</summary>
    public int UnitsConsumed { get; set; }
    public DateTime FirstAnalysedAt { get; set; }
    public DateTime LastAnalysedAt { get; set; }
    /// <summary>Super admin resets of the attempt limits (audit-logged); analyses before LastResetAt don't count.</summary>
    public int ResetCount { get; set; }
    public DateTime? LastResetAt { get; set; }
    public int? LastResetByUserId { get; set; }
}

/// <summary>
/// One AI analysis of one answer of a test (Moodle slot or Provas question). The attempt limits read it:
/// a test's analyses = the highest count of any of its answers (3 in a rolling 24 hours, 7 in total).
/// </summary>
public class CorrectionAnalysis : ITenantScoped
{
    public long Id { get; set; }
    public int UniversityId { get; set; }
    public long LedgerId { get; set; }
    /// <summary>Moodle slot or Provas question id.</summary>
    public string AnswerKey { get; set; } = string.Empty;
    public DateTime AnalysedAt { get; set; }
    public int? RequestedByUserId { get; set; }
    /// <summary>Grading job id or Provas request id, for tracing.</summary>
    public string? RequestRef { get; set; }
}
