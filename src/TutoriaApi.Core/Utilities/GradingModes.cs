using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Utilities;

/// <summary>
/// Which kind of help the AI grading assistant gives an institution.
///
///   feedback (default) — formative feedback drafts only, NEVER a grade.
///   score   — the AI also suggests a grade from the rubric, with evidence and a
///             confidence level; a person decides it. Only switched on by a Tutoria
///             super_admin with a contract reference, only for jobs sent with the
///             institution's own API key.
///             * corporate (outside MEC): quick confirm, unchanged.
///             * MEC institution ("university"): "guarded score". Resolução CNE/CP 1/2026
///               treats AI pre-correction as high risk, allowed only as preparation for the
///               professor's own correction, never bulk-validated (Art. 40 §1 X, §4; Art. 41 IX).
///               Needs the institution's safeguards attestation (ScoreAttestedAt), and every
///               client must make the professor read each whole answer before seeing the
///               suggestion, never pre-fill the grade, and confirm each answer by hand.
///
/// "score needs corporate or an attestation" is also a database check constraint on
/// Universities. The worker re-checks the university before scoring (defense in depth).
/// </summary>
public static class GradingModes
{
    public const string Feedback = "feedback";
    public const string Score = "score";

    public const string InstitutionUniversity = "university";
    public const string InstitutionCorporate = "corporate";

    public static readonly IReadOnlyList<string> AllModes = new[] { Feedback, Score };
    public static readonly IReadOnlyList<string> AllInstitutionTypes = new[] { InstitutionUniversity, InstitutionCorporate };

    public static bool IsValidMode(string? mode) => mode != null && AllModes.Contains(mode);
    public static bool IsValidInstitutionType(string? type) => type != null && AllInstitutionTypes.Contains(type);

    /// <summary>Whether this combination may be stored at all.</summary>
    public static bool IsAllowedCombination(string institutionType, string gradingMode, bool attested = false)
        => gradingMode == Feedback || institutionType == InstitutionCorporate || attested;

    /// <summary>A MEC (education) institution — anything that is not corporate training.</summary>
    public static bool IsEducation(University? university)
        => university != null && university.InstitutionType != InstitutionCorporate;

    /// <summary>Score mode at a MEC institution: suggestion only, read-first, per-answer confirmation.</summary>
    public static bool IsGuardedScore(University? university, bool trustedCaller)
        => Effective(university, trustedCaller) == Score && IsEducation(university);

    /// <summary>
    /// The mode a grading job actually runs with. Score only when the university has score mode
    /// on (corporate, or a MEC institution with the safeguards attestation: guarded score), and
    /// the caller is trusted for it: a signed-in
    /// dashboard user or the institution's own key — never the legacy shared key,
    /// which works for every institution and has leaked before.
    /// </summary>
    public static string Effective(University? university, bool trustedCaller)
    {
        if (university == null || !trustedCaller) return Feedback;
        if (university.GradingMode != Score) return Feedback;
        return university.InstitutionType == InstitutionCorporate || university.ScoreAttestedAt != null
            ? Score
            : Feedback;
    }
}
