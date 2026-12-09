using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Utilities;

/// <summary>
/// Rules of the Provas (graded exams) module. tutoria-api (app/services/exams) mirrors the
/// status logic for students — keep both in sync.
/// </summary>
public static class ExamRules
{
    public const string ModeSchedule = "schedule";
    public const string ModeManual = "manual";
    public static readonly string[] Modes = { ModeSchedule, ModeManual };

    public const string TypeMultipleChoice = "multiple_choice";
    public const string TypeOpen = "open";
    public static readonly string[] QuestionTypes = { TypeMultipleChoice, TypeOpen };

    public const string AttemptInProgress = "in_progress";
    public const string AttemptSubmitted = "submitted";
    public const string AttemptExpired = "expired";

    public const string ReviewPending = "pending";
    public const string ReviewApproved = "approved";
    /// <summary>Assistant drafts per answer (first + regenerations); enforced by tutoria-api.</summary>
    public const int MaxAiDraftsPerAnswer = 3;

    public const string AssistantFeedback = "feedback";
    public const string AssistantScore = "score";
    /// <summary>Score at a MEC institution: read first, suggestion only, confirm each answer.</summary>
    public const string AssistantGuardedScore = "guarded_score";

    public const string SuggestionAccepted = "accepted";
    public const string SuggestionChanged = "changed";

    public const string AppealOpen = "open";
    public const string AppealAnswered = "answered";
    public const int MaxOpenAppealsPerAttempt = 3;

    /// <summary>How the assistant helps in the professor's review of this institution's exams.</summary>
    public static string AssistantMode(University? university)
    {
        if (GradingModes.Effective(university, trustedCaller: true) != GradingModes.Score) return AssistantFeedback;
        return GradingModes.IsEducation(university) ? AssistantGuardedScore : AssistantScore;
    }

    public const string StatusHidden = "hidden";
    public const string StatusUpcoming = "upcoming";
    public const string StatusOpen = "open";
    public const string StatusClosed = "closed";

    public const int MinOptions = 2;
    public const int MaxOptions = 6;
    public const int MaxAttemptsLimit = 10;
    public const int MaxTimeLimitMinutes = 600;
    public const int PinLength = 6;

    public static readonly string[] IntegrityEventTypes =
    {
        "left_page", "paste", "copy_blocked", "context_menu_blocked", "keyless_input",
        "fullscreen_exit", "ai_extension", "concurrent_session", "resumed",
    };

    /// <summary>What the student sees right now (hidden / upcoming / open / closed).</summary>
    public static string Status(Exam exam, DateTime nowUtc)
    {
        if (!exam.IsVisible || exam.DeletedAt != null) return StatusHidden;
        if (exam.AvailabilityMode == ModeManual)
            return exam.IsOpen ? StatusOpen : exam.ClosedAt != null ? StatusClosed : StatusUpcoming;
        if (exam.OpensAt == null || exam.ClosesAt == null) return StatusUpcoming;
        if (nowUtc < exam.OpensAt.Value) return StatusUpcoming;
        return nowUtc < exam.ClosesAt.Value ? StatusOpen : StatusClosed;
    }

    /// <summary>Effective attempt status: an in-progress attempt past its deadline counts as expired.</summary>
    public static string EffectiveAttemptStatus(ExamAttempt attempt, DateTime nowUtc)
        => attempt.Status == AttemptInProgress && attempt.DeadlineAt != null && attempt.DeadlineAt.Value <= nowUtc
            ? AttemptExpired
            : attempt.Status;

    /// <summary>
    /// Similarity used for the practice-bank warning: same text after normalisation, one
    /// containing the other (shorter ≥ 30 chars), or word-set Jaccard ≥ 0.8.
    /// </summary>
    public static bool IsSimilar(string a, string b)
    {
        var na = Normalize(a);
        var nb = Normalize(b);
        if (na.Length == 0 || nb.Length == 0) return false;
        if (na == nb) return true;
        var shorter = na.Length <= nb.Length ? na : nb;
        var longer = ReferenceEquals(shorter, na) ? nb : na;
        if (shorter.Length >= 30 && longer.Contains(shorter, StringComparison.Ordinal)) return true;
        var wa = na.Split(' ').ToHashSet();
        var wb = nb.Split(' ').ToHashSet();
        var inter = wa.Count(wb.Contains);
        var union = wa.Count + wb.Count - inter;
        return union > 0 && (double)inter / union >= 0.8;
    }

    public static string Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }
        return Regex.Replace(sb.ToString(), "\\s+", " ").Trim();
    }

    /// <summary>
    /// "Vale conferir": signals strong enough to suggest a look. An installed AI extension is listed
    /// but doesn't flag on its own: it shows the extension exists, not that it was used.
    /// </summary>
    public static bool IsFlagged(IntegritySummary s)
        => s.Paste > 0 || s.KeylessInput > 0 || s.ConcurrentSession > 0 || s.LeftPageSeconds >= 30;

    /// <summary>
    /// At an education (MEC) institution, in any grading mode, an open answer is read whole by the
    /// reviewer before the assistant helps on it or it is confirmed (CNE/CP 1/2026 Art. 40 §4).
    /// </summary>
    public static bool ReadRequired(University? university, ExamQuestion question)
        => question.Type == TypeOpen && GradingModes.IsEducation(university);
}

/// <summary>Counts of integrity signals of one attempt.</summary>
public class IntegritySummary
{
    public int LeftPage { get; set; }
    public int LeftPageSeconds { get; set; }
    public int Paste { get; set; }
    public int PastedChars { get; set; }
    public int CopyBlocked { get; set; }
    public int KeylessInput { get; set; }
    public int FullscreenExit { get; set; }
    public int AiExtension { get; set; }
    public int ConcurrentSession { get; set; }
    public int Resumed { get; set; }

    public static IntegritySummary From(IEnumerable<ExamIntegrityEvent> events)
    {
        var s = new IntegritySummary();
        long awayMs = 0;
        foreach (var e in events)
        {
            switch (e.Type)
            {
                case "left_page": s.LeftPage++; awayMs += Math.Max(0, e.DurationMs ?? 0); break;
                case "paste": s.Paste++; s.PastedChars += Math.Max(0, e.Chars ?? 0); break;
                case "copy_blocked": s.CopyBlocked++; break;
                case "keyless_input": s.KeylessInput++; break;
                case "fullscreen_exit": s.FullscreenExit++; break;
                case "ai_extension": s.AiExtension++; break;
                case "concurrent_session": s.ConcurrentSession++; break;
                case "resumed": s.Resumed++; break;
            }
        }
        s.LeftPageSeconds = (int)Math.Min(int.MaxValue, awayMs / 1000);
        return s;
    }
}
