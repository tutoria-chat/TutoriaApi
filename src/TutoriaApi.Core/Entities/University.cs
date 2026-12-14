namespace TutoriaApi.Core.Entities;

public class University : BaseEntity
{
    public required string Name { get; set; }
    public required string Code { get; set; } // Fantasy Name (Nome Fantasia) - e.g., USP, BYU
    public string? Description { get; set; }

    // Address fields
    public string? Address { get; set; } // Deprecated: Use individual address fields below
    public string? PostalCode { get; set; } // Postal code (ZIP in US, CEP in Brazil, etc.)
    public string? Street { get; set; }
    public string? StreetNumber { get; set; }
    public string? Complement { get; set; }
    public string? Neighborhood { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Country { get; set; }

    public string? TaxId { get; set; } // CNPJ in Brazil, Tax ID in other countries
    public string? ContactEmail { get; set; }
    public string? ContactPhone { get; set; }
    public string? ContactPerson { get; set; }
    public string? Website { get; set; }

    // Subscription tier (1 = Basic, 2 = Standard, 3 = Premium)
    public int SubscriptionTier { get; set; } = 3;

    // Stripe & enterprise fields
    public string? StripeCustomerId { get; set; }
    public bool IsEnterprise { get; set; }
    public bool HasAssignments { get; set; }
    public bool HasAIQuizzes { get; set; }
    /// <summary>Tutor chat (widget) contracted. Off for a grading-only (Moodle correction +
    /// integrity) customer: the widget refuses sessions and chat for the institution.</summary>
    public bool HasTutorChat { get; set; } = true;
    /// <summary>Tutor messages per student per Brasília day (institutional students; the student
    /// app uses its plans). Enforced by tutoria-api with StudentDailyUsage.</summary>
    public int DailyChatMessageLimit { get; set; } = 75;
    /// <summary>Provas module (graded exams in the widget) contracted. Off by default; super admin only.</summary>
    public bool HasExams { get; set; }

    /// <summary>
    /// When true, professors of this institution may create disciplines themselves (they are assigned
    /// to the ones they create). Off by default; managers or super admins switch it.
    /// </summary>
    public bool AllowProfessorCourseCreation { get; set; }
    /// <summary>AI grading: re-analyses allowed per quiz in a rolling 24 hours (never unlimited, min 1).</summary>
    public int GradingDailyReanalysisLimit { get; set; } = 3;
    /// <summary>AI grading: re-analyses allowed per quiz in total; Tutoria staff can grant paid extras.</summary>
    public int GradingTotalReanalysisLimit { get; set; } = 10;
    public int? CreatedByUserId { get; set; }
    public int? MaxCourses { get; set; }
    public int? MaxModules { get; set; }
    public int? MaxStudents { get; set; }

    /// <summary>
    /// Trusted web origins (scheme://host[:port], one per line) that may call the API
    /// from a browser — the institution's LMS/Moodle etc. Powers the dynamic CORS
    /// allowlist (see ITrustedOriginsProvider). Null/empty = none beyond our defaults.
    /// </summary>
    public string? AllowedOrigins { get; set; }

    /// <summary>
    /// True for the TutorIA Estudantes (B2C) tenant: independent students who sign
    /// up in the app and pay per student. Institutional rules don't apply to it.
    /// </summary>
    public bool IsConsumer { get; set; }

    /// <summary>
    /// "university" (default: under MEC/CNE) or "corporate" (internal training at a
    /// company, outside the MEC system). See <see cref="Utilities.GradingModes"/>.
    /// </summary>
    public string InstitutionType { get; set; } = Utilities.GradingModes.InstitutionUniversity;

    /// <summary>
    /// "feedback" (default: AI writes feedback drafts, never a grade) or "score"
    /// (AI also suggests a grade; corporate institutions only, super_admin sets it).
    /// </summary>
    public string GradingMode { get; set; } = Utilities.GradingModes.Feedback;

    /// <summary>Audit: when and by whom the grading mode / institution type last changed,
    /// and the contract that allowed score mode.</summary>
    public DateTime? GradingModeChangedAt { get; set; }
    public int? GradingModeChangedByUserId { get; set; }
    public string? GradingModeContractRef { get; set; }

    /// <summary>
    /// MEC institutions may use score mode only after the institution attests the high-risk
    /// safeguards of Resolução CNE/CP 1/2026 (impact assessment, RIPD, students informed,
    /// contest channel, professor decides every grade). JSON of the attestation; set with
    /// ScoreAttestedAt by a super admin. See <see cref="Utilities.GradingModes"/>.
    /// </summary>
    public string? ScoreAttestationJson { get; set; }
    public DateTime? ScoreAttestedAt { get; set; }
    public int? ScoreAttestedByUserId { get; set; }

    /// <summary>
    /// Provas "Avançado": released grades are POSTed to this https URL of the institution's own
    /// system, signed with HMAC-SHA256 (see <see cref="Utilities.GradePush"/>). The secret is never
    /// stored: it is derived from the server key + GradePushSecretVersion (0 = none generated yet).
    /// </summary>
    public string? GradePushUrl { get; set; }
    public bool GradePushEnabled { get; set; }
    public int GradePushSecretVersion { get; set; }
    /// <summary>Last 4 characters of the current secret, to recognise it in the dashboard.</summary>
    public string? GradePushSecretHint { get; set; }

    // Navigation properties
    public UniversityPersonalization? Personalization { get; set; }
    public ICollection<Course> Courses { get; set; } = new List<Course>();
    public ICollection<Professor> Professors { get; set; } = new List<Professor>();
    public ICollection<Major> Majors { get; set; } = new List<Major>();
}
