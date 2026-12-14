namespace TutoriaApi.Core.Entities;

public class Assignment : BaseEntity
{
    // Assignments belong to the whole course, not a single module — every student
    // in the course sees the same list regardless of which module they entered from.
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;

    /// <summary>
    /// Optional placement in one module of the course outline. Placement only: the course stays the
    /// owner and every student of the course still sees the task. Cleared when the module is deleted.
    /// </summary>
    public int? ModuleId { get; set; }
    public Module? Module { get; set; }

    public required string Title { get; set; }
    public string? Description { get; set; }

    public DateTime DueDate { get; set; }
    public bool IsPublished { get; set; } = false;
    public bool IsActive { get; set; } = true;

    // S3 storage — separate from File entity to avoid triggering RAG/quiz pipelines
    public required string S3Key { get; set; }
    public required string OriginalFileName { get; set; }
    public long FileSizeBytes { get; set; }
    public required string ContentType { get; set; }

    // Comma-separated keywords the AI should focus on when giving feedback
    public string? Keywords { get; set; }

    /// <summary>
    /// Professor-defined grading criteria / rubric description shown to students and used by AI for grading.
    /// </summary>
    public string? GradingCriteria { get; set; }

    // Optional rubric file (evaluation criteria uploaded by professor)
    public string? RubricS3Key { get; set; }
    public string? RubricOriginalFileName { get; set; }
    public long? RubricFileSizeBytes { get; set; }
    public string? RubricContentType { get; set; }

    // Cached text extracted from the assignment document — populated lazily by tutoria-api on first chat access
    public string? ExtractedText { get; set; }

    public int CreatedByUserId { get; set; }
    public User CreatedBy { get; set; } = null!;

    public ICollection<AssignmentSubmission> Submissions { get; set; } = new List<AssignmentSubmission>();

    /// <summary>Supplementary reference files professors upload alongside the assignment.</summary>
    public ICollection<AssignmentContextFile> ContextFiles { get; set; } = new List<AssignmentContextFile>();
}
