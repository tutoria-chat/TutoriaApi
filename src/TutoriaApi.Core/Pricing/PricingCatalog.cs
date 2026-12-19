namespace TutoriaApi.Core.Pricing;

/// <summary>
/// How an institution pays. Stored as these exact strings; shown in PT-BR as
/// "Por aluno, sem limite" and "Licenciado".
/// </summary>
public static class PricingModes
{
    public const string PerStudentUnlimited = "PerStudentUnlimited";
    public const string Licensed = "Licensed";

    public static bool IsValid(string? mode) => mode is PerStudentUnlimited or Licensed;
}

/// <summary>The three types of student in a contract. Each type has its own price.</summary>
public static class StudentTypes
{
    public const string ChatOnly = "chatOnly";
    public const string Both = "both";
    public const string GradingOnly = "gradingOnly";
}

/// <summary>
/// The one place that holds every pricing number (version 3, December 2026). Everything else reads
/// from here. Internal: the platform value, expected messages and floors are super admin only.
/// </summary>
public static class PricingCatalog
{
    public const string Version = "v3";

    // ---- Licensed ----
    /// <summary>Platform value per month, split among all the students of the contract.</summary>
    public const decimal PlatformMonthly = 4990m;
    /// <summary>The lowest platform value per month (half): the only block a negotiation can discount.</summary>
    public const decimal PlatformFloorMonthly = 2495m;
    public const decimal PricePerExpectedMessage = 0.04m;
    public const decimal PricePerCorrection = 0.80m;

    /// <summary>Message limit per student per month → messages a student is expected to send.</summary>
    public static readonly IReadOnlyDictionary<int, int> MessageOptions = new Dictionary<int, int>
    {
        [50] = 10,
        [100] = 30,
        [200] = 60,
    };

    /// <summary>Corrections per student with grading per year.</summary>
    public static readonly IReadOnlyList<int> CorrectionOptions = new[] { 16, 24, 32, 48, 60 };

    // ---- Both modes ----
    public const decimal SetupFee = 10000m;
    public static readonly IReadOnlyList<int> LengthOptions = new[] { 6, 12 };

    // ---- Por aluno, sem limite ----
    public const decimal PerStudentChatOnly = 6.00m;
    public const decimal PerStudentGradingOnly = 4.00m;
    public const decimal PerStudentBoth = 7.00m;
    public const decimal PerStudentChatOnlyMinimum = 4.80m;
    public const decimal PerStudentGradingOnlyMinimum = 3.50m;
    public const decimal PerStudentBothMinimum = 6.00m;

    // ---- Correction attempts per student test (owner 12-18) ----
    /// <summary>Licensed (and no contract): analyses of one student's test in a rolling 24 hours.</summary>
    public const int CorrectionAnalysesPerDayLicensed = 3;
    /// <summary>Licensed (and no contract): analyses of one student's test in total (the first one included).</summary>
    public const int CorrectionAnalysesTotalLicensed = 7;
    /// <summary>"Por aluno, sem limite" pays more per student, so it gets more: 6 in 24 hours.</summary>
    public const int CorrectionAnalysesPerDayPerStudent = 6;
    /// <summary>"Por aluno, sem limite": 15 in total.</summary>
    public const int CorrectionAnalysesTotalPerStudent = 15;
    /// <summary>Provas: "Corrigir prova" requests per student exam.</summary>
    public const int ExamCorrectionRequestsPerTest = 3;
    /// <summary>Open-ended questions analysed per test: a system limitation, the first 10 found.</summary>
    public const int MaxOpenQuestionsPerTest = 10;

    /// <summary>Upper bound of students in one simulation or contract (sanity limit, not a business rule).</summary>
    public const int MaxStudentsPerType = 1_000_000;

    public static decimal PerStudentPrice(string type) => type switch
    {
        StudentTypes.ChatOnly => PerStudentChatOnly,
        StudentTypes.Both => PerStudentBoth,
        StudentTypes.GradingOnly => PerStudentGradingOnly,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public static decimal PerStudentMinimum(string type) => type switch
    {
        StudentTypes.ChatOnly => PerStudentChatOnlyMinimum,
        StudentTypes.Both => PerStudentBothMinimum,
        StudentTypes.GradingOnly => PerStudentGradingOnlyMinimum,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}
