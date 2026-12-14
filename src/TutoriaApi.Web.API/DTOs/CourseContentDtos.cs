namespace TutoriaApi.Web.API.DTOs;

/// <summary>New outline order: every active module of the course, each once.</summary>
public class ModuleOrderRequest
{
    public List<int>? ModuleIds { get; set; }
}

/// <summary>Course-wide assistant instructions; null or blank clears them (built-in default).</summary>
public class CourseAssistantRequest
{
    public string? Instructions { get; set; }
}

public class CourseAssistantModuleDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Position { get; set; }
    /// <summary>The module's own instructions; null when it follows the course default.</summary>
    public string? Instructions { get; set; }
    public bool UsesCourseDefault { get; set; }
    public string TutorLanguage { get; set; } = "pt-br";
}

public class CourseAssistantDto
{
    public int CourseId { get; set; }
    public string? Instructions { get; set; }
    public List<CourseAssistantModuleDto> Modules { get; set; } = new();
}
