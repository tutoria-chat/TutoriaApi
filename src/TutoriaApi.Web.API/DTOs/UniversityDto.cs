using System.ComponentModel.DataAnnotations;

namespace TutoriaApi.Web.API.DTOs;

public class UniversityDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty; // Fantasy Name (Nome Fantasia)
    public string? Description { get; set; }

    // Address fields
    public string? Address { get; set; } // Deprecated
    public string? PostalCode { get; set; }
    public string? Street { get; set; }
    public string? StreetNumber { get; set; }
    public string? Complement { get; set; }
    public string? Neighborhood { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Country { get; set; }

    public string? TaxId { get; set; } // CNPJ in Brazil
    public string? ContactEmail { get; set; }
    public string? ContactPhone { get; set; }
    public string? ContactPerson { get; set; }
    public string? Website { get; set; }
    public int SubscriptionTier { get; set; } // 1 = Basic, 2 = Standard, 3 = Premium

    // Plan limits & enterprise config
    public bool IsEnterprise { get; set; }
    public bool HasAssignments { get; set; }
    public bool HasAIQuizzes { get; set; }
    public bool HasTutorChat { get; set; } = true;
    public bool HasExams { get; set; }
    public bool AllowProfessorCourseCreation { get; set; }
    public int DailyChatMessageLimit { get; set; } = 75;
    /// <summary>"PerStudentUnlimited" (also when there is no contract) or "Licensed".</summary>
    public string PricingMode { get; set; } = "PerStudentUnlimited";
    /// <summary>True when the institution has an active contract.</summary>
    public bool HasContract { get; set; }
    public int? MaxCourses { get; set; }
    public int? MaxModules { get; set; }
    public int? MaxStudents { get; set; }

    // Grading assistant mode (read-only here; changed via PUT {id}/grading-mode, super_admin).
    public string InstitutionType { get; set; } = "university";
    public string GradingMode { get; set; } = "feedback";

    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    // Widget branding (from UniversityPersonalization)
    public string? WidgetPrimaryColor { get; set; }
    public string? WidgetSecondaryColor { get; set; }
    public string? WidgetDefaultTheme { get; set; }
    public int? WidgetBubbleOpacity { get; set; }
}

public class UniversityCreateRequest
{
    [Required(ErrorMessage = "Name is required")]
    [MaxLength(255, ErrorMessage = "Name cannot exceed 255 characters")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Code is required")]
    [MaxLength(50, ErrorMessage = "Code cannot exceed 50 characters")]
    public string Code { get; set; } = string.Empty; // Fantasy Name (Nome Fantasia)

    public string? Description { get; set; }

    // Address fields
    [MaxLength(500, ErrorMessage = "Address cannot exceed 500 characters")]
    public string? Address { get; set; } // Deprecated

    [MaxLength(20, ErrorMessage = "Postal code cannot exceed 20 characters")]
    public string? PostalCode { get; set; }

    [MaxLength(200, ErrorMessage = "Street cannot exceed 200 characters")]
    public string? Street { get; set; }

    [MaxLength(20, ErrorMessage = "Street number cannot exceed 20 characters")]
    public string? StreetNumber { get; set; }

    [MaxLength(100, ErrorMessage = "Complement cannot exceed 100 characters")]
    public string? Complement { get; set; }

    [MaxLength(100, ErrorMessage = "Neighborhood cannot exceed 100 characters")]
    public string? Neighborhood { get; set; }

    [MaxLength(100, ErrorMessage = "City cannot exceed 100 characters")]
    public string? City { get; set; }

    [MaxLength(50, ErrorMessage = "State cannot exceed 50 characters")]
    public string? State { get; set; }

    [MaxLength(50, ErrorMessage = "Country cannot exceed 50 characters")]
    public string? Country { get; set; }

    [MaxLength(20, ErrorMessage = "Tax ID cannot exceed 20 characters")]
    public string? TaxId { get; set; }

    [EmailAddress(ErrorMessage = "Invalid email address")]
    [MaxLength(255, ErrorMessage = "Contact email cannot exceed 255 characters")]
    public string? ContactEmail { get; set; }

    [MaxLength(50, ErrorMessage = "Contact phone cannot exceed 50 characters")]
    public string? ContactPhone { get; set; }

    [MaxLength(200, ErrorMessage = "Contact person cannot exceed 200 characters")]
    public string? ContactPerson { get; set; }

    [MaxLength(255, ErrorMessage = "Website cannot exceed 255 characters")]
    public string? Website { get; set; }

    [Range(1, 3, ErrorMessage = "Subscription tier must be between 1 and 3")]
    public int SubscriptionTier { get; set; } = 3;

    // Plan limits & enterprise config (Super Admin only)
    public bool IsEnterprise { get; set; }
    public bool HasAssignments { get; set; }
    public bool HasAIQuizzes { get; set; }
    /// <summary>Tutor chat contracted; false = grading-only (Moodle correction + integrity).</summary>
    public bool HasTutorChat { get; set; } = true;
    /// <summary>Provas module (graded exams in the widget).</summary>
    public bool HasExams { get; set; }
    /// <summary>Tutor messages per student per day (1–1000).</summary>
    [Range(1, 1000, ErrorMessage = "Daily message limit must be between 1 and 1000")]
    public int DailyChatMessageLimit { get; set; } = 75;
    public int? MaxCourses { get; set; }
    public int? MaxModules { get; set; }
    public int? MaxStudents { get; set; }
}

public class UniversityUpdateRequest
{
    [MaxLength(255, ErrorMessage = "Name cannot exceed 255 characters")]
    public string? Name { get; set; }

    [MaxLength(50, ErrorMessage = "Code cannot exceed 50 characters")]
    public string? Code { get; set; }

    public string? Description { get; set; }

    // Address fields
    [MaxLength(500, ErrorMessage = "Address cannot exceed 500 characters")]
    public string? Address { get; set; } // Deprecated

    [MaxLength(20, ErrorMessage = "Postal code cannot exceed 20 characters")]
    public string? PostalCode { get; set; }

    [MaxLength(200, ErrorMessage = "Street cannot exceed 200 characters")]
    public string? Street { get; set; }

    [MaxLength(20, ErrorMessage = "Street number cannot exceed 20 characters")]
    public string? StreetNumber { get; set; }

    [MaxLength(100, ErrorMessage = "Complement cannot exceed 100 characters")]
    public string? Complement { get; set; }

    [MaxLength(100, ErrorMessage = "Neighborhood cannot exceed 100 characters")]
    public string? Neighborhood { get; set; }

    [MaxLength(100, ErrorMessage = "City cannot exceed 100 characters")]
    public string? City { get; set; }

    [MaxLength(50, ErrorMessage = "State cannot exceed 50 characters")]
    public string? State { get; set; }

    [MaxLength(50, ErrorMessage = "Country cannot exceed 50 characters")]
    public string? Country { get; set; }

    [MaxLength(20, ErrorMessage = "Tax ID cannot exceed 20 characters")]
    public string? TaxId { get; set; }

    [EmailAddress(ErrorMessage = "Invalid email address")]
    [MaxLength(255, ErrorMessage = "Contact email cannot exceed 255 characters")]
    public string? ContactEmail { get; set; }

    [MaxLength(50, ErrorMessage = "Contact phone cannot exceed 50 characters")]
    public string? ContactPhone { get; set; }

    [MaxLength(200, ErrorMessage = "Contact person cannot exceed 200 characters")]
    public string? ContactPerson { get; set; }

    [MaxLength(255, ErrorMessage = "Website cannot exceed 255 characters")]
    public string? Website { get; set; }

    [Range(1, 3, ErrorMessage = "Subscription tier must be between 1 and 3")]
    public int? SubscriptionTier { get; set; }

    // Plan limits & enterprise config (Super Admin only)
    public bool? IsEnterprise { get; set; }
    public bool? HasAssignments { get; set; }
    public bool? HasAIQuizzes { get; set; }
    /// <summary>Tutor chat contracted; false = grading-only (Moodle correction + integrity).</summary>
    public bool? HasTutorChat { get; set; }
    /// <summary>Provas module (graded exams in the widget).</summary>
    public bool? HasExams { get; set; }
    /// <summary>Tutor messages per student per day (1–1000).</summary>
    [Range(1, 1000, ErrorMessage = "Daily message limit must be between 1 and 1000")]
    public int? DailyChatMessageLimit { get; set; }
    public int? MaxCourses { get; set; }
    public int? MaxModules { get; set; }
    public int? MaxStudents { get; set; }
}

public class TrustedOriginsUpdateRequest
{
    /// <summary>Web addresses the institution's systems (LMS/Moodle) will connect from.
    /// Full URLs or bare hosts are accepted; the server normalizes them.</summary>
    public List<string> Origins { get; set; } = new();
}

public class UniversityAppearanceUpdateRequest
{
    [MaxLength(7, ErrorMessage = "Primary color must be a hex value (e.g. #7C3AED)")]
    [RegularExpression(@"^#[0-9A-Fa-f]{6}$", ErrorMessage = "Primary color must be a valid hex color (e.g. #7C3AED)")]
    public string? WidgetPrimaryColor { get; set; }

    [MaxLength(7, ErrorMessage = "Secondary color must be a hex value")]
    [RegularExpression(@"^#[0-9A-Fa-f]{6}$", ErrorMessage = "Secondary color must be a valid hex color")]
    public string? WidgetSecondaryColor { get; set; }

    [RegularExpression(@"^(light|dark|auto)$", ErrorMessage = "Default theme must be 'light', 'dark', or 'auto'")]
    public string WidgetDefaultTheme { get; set; } = "auto";

    [Range(0, 100, ErrorMessage = "Bubble opacity must be between 0 and 100")]
    public int? WidgetBubbleOpacity { get; set; }
}

public class UniversityWithCoursesDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty; // Fantasy Name (Nome Fantasia)
    public string? Description { get; set; }

    // Address fields
    public string? Address { get; set; } // Deprecated
    public string? PostalCode { get; set; }
    public string? Street { get; set; }
    public string? StreetNumber { get; set; }
    public string? Complement { get; set; }
    public string? Neighborhood { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? Country { get; set; }

    public string? TaxId { get; set; }
    public string? ContactEmail { get; set; }
    public string? ContactPhone { get; set; }
    public string? ContactPerson { get; set; }
    public string? Website { get; set; }
    public int SubscriptionTier { get; set; } // 1 = Basic, 2 = Standard, 3 = Premium

    // Plan limits & enterprise config
    public bool IsEnterprise { get; set; }
    public bool HasAssignments { get; set; }
    public bool HasAIQuizzes { get; set; }
    public bool HasTutorChat { get; set; } = true;
    public bool HasExams { get; set; }
    public bool AllowProfessorCourseCreation { get; set; }
    public int DailyChatMessageLimit { get; set; } = 75;
    /// <summary>"PerStudentUnlimited" (also when there is no contract) or "Licensed".</summary>
    public string PricingMode { get; set; } = "PerStudentUnlimited";
    /// <summary>True when the institution has an active contract.</summary>
    public bool HasContract { get; set; }
    public string InstitutionType { get; set; } = "university";
    public string GradingMode { get; set; } = "feedback";
    public int? MaxCourses { get; set; }
    public int? MaxModules { get; set; }
    public int? MaxStudents { get; set; }

    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public int ProfessorsCount { get; set; }
    public int CoursesCount { get; set; }
    public int StudentsCount { get; set; }
    public List<CourseDetailDto> Courses { get; set; } = new();
    public List<MajorDto> Majors { get; set; } = new();
}

public class CourseDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string? Description { get; set; }
}

public class PaginatedResponse<T>
{
    public List<T> Items { get; set; } = new();
    public int Total { get; set; }
    public int Page { get; set; }
    public int Size { get; set; }
    public int Pages { get; set; }
}

/// <summary>Super_admin request to change an institution's grading mode.</summary>
public class GradingModeUpdateRequest
{
    /// <summary>"university" (under MEC/CNE) or "corporate" (internal training, outside MEC).</summary>
    [Required]
    [MaxLength(20)]
    public string InstitutionType { get; set; } = "university";

    /// <summary>"feedback" (never a grade) or "score" (AI suggests a grade; corporate only).</summary>
    [Required]
    [MaxLength(20)]
    public string GradingMode { get; set; } = "feedback";

    /// <summary>The signed contract that allows score mode (required for score).</summary>
    [MaxLength(255)]
    public string? ContractRef { get; set; }

    /// <summary>Required for score mode at a MEC institution ("university").</summary>
    public ScoreAttestationDto? Attestation { get; set; }
}

/// <summary>A MEC institution's safeguards for score mode (Resolução CNE/CP 1/2026).</summary>
public class ScoreAttestationDto
{
    [MaxLength(200)] public string SignatoryName { get; set; } = "";
    [MaxLength(200)] public string SignatoryRole { get; set; } = "";
    public bool ImpactAssessment { get; set; }
    public bool DataProtectionReport { get; set; }
    public bool StudentsInformed { get; set; }
    public bool ContestChannel { get; set; }
    public bool HumanDecision { get; set; }
    public DateTime? AttestedAt { get; set; }
    public int? AttestedByUserId { get; set; }
}

public class GradingModeResponse
{
    public int UniversityId { get; set; }
    public string InstitutionType { get; set; } = "university";
    public string GradingMode { get; set; } = "feedback";
    public DateTime? ChangedAt { get; set; }
    public int? ChangedByUserId { get; set; }
    public string? ContractRef { get; set; }
    public bool EducationInstitution { get; set; }
    /// <summary>Score at a MEC institution: suggestion only, read first, confirm each answer.</summary>
    public bool GuardedScore { get; set; }
    public ScoreAttestationDto? Attestation { get; set; }
}

/// <summary>PUT api/universities/{id}/settings/course-creation</summary>
public class CourseCreationSettingRequest
{
    public bool Allow { get; set; }
}
