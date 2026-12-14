namespace TutoriaApi.Core.Utilities;

/// <summary>Where a module's effective assistant instructions come from.</summary>
public enum AssistantInstructionsSource
{
    /// <summary>The module's own SystemPrompt.</summary>
    Module,

    /// <summary>The course-wide default (<c>Course.AssistantInstructions</c>).</summary>
    Course,

    /// <summary>Neither has text: the built-in default of the AI service applies.</summary>
    BuiltIn,
}

/// <summary>
/// The effective assistant instructions of a module:
///   1. its own SystemPrompt when it is non-empty after trimming;
///   2. otherwise the course's AssistantInstructions when non-empty after trimming;
///   3. otherwise the built-in default (text owned by tutoria-api, Python).
/// tutoria-api mirrors this rule in <c>tutoria_shared/utils/assistant_instructions.py</c> (tutoria-api and tutoria-worker): keep both in sync.
/// </summary>
public static class AssistantInstructionsRule
{
    /// <summary>Trimmed text, or null when nothing is left.</summary>
    public static string? Normalize(string? text)
    {
        var trimmed = text?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>True when the module has no instructions of its own (it follows the course default).</summary>
    public static bool UsesCourseDefault(string? moduleSystemPrompt) => Normalize(moduleSystemPrompt) == null;

    /// <summary>Which level decides the module's instructions.</summary>
    public static AssistantInstructionsSource SourceOf(string? moduleSystemPrompt, string? courseInstructions)
    {
        if (Normalize(moduleSystemPrompt) != null) return AssistantInstructionsSource.Module;
        if (Normalize(courseInstructions) != null) return AssistantInstructionsSource.Course;
        return AssistantInstructionsSource.BuiltIn;
    }

    /// <summary>
    /// The instructions the assistant runs with. The module's own text is returned as stored (only an
    /// all-blank one is skipped), the course text likewise; <paramref name="builtInDefault"/> when neither has text.
    /// </summary>
    public static string Effective(string? moduleSystemPrompt, string? courseInstructions, string builtInDefault)
    {
        return SourceOf(moduleSystemPrompt, courseInstructions) switch
        {
            AssistantInstructionsSource.Module => moduleSystemPrompt!,
            AssistantInstructionsSource.Course => courseInstructions!,
            _ => builtInDefault,
        };
    }
}
