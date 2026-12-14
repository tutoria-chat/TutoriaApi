using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.DTOs;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// The course page's "Conteúdo" outline: module order and the course-wide assistant instructions.
/// Staff who can work on the course only (<see cref="ICourseAccessService"/>).
/// </summary>
[ApiController]
[Route("api/courses")]
[Authorize(Policy = "ProfessorOrAbove")]
public class CourseContentController : ControllerBase
{
    private readonly ICourseContentService _content;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<CourseContentController> _logger;

    public CourseContentController(
        ICourseContentService content,
        ICurrentUserService currentUser,
        ILogger<CourseContentController> logger)
    {
        _content = content;
        _currentUser = currentUser;
        _logger = logger;
    }

    /// <summary>Sets the outline order: <c>moduleIds</c> = every active module of the course, each once.</summary>
    /// <response code="204">Order saved.</response>
    /// <response code="400"><c>invalid_module_order</c>.</response>
    [HttpPut("{courseId}/modules/order")]
    public async Task<ActionResult> ReorderModules(int courseId, [FromBody] ModuleOrderRequest? request)
    {
        try
        {
            await _content.ReorderModulesAsync(courseId, request?.ModuleIds, _currentUser.GetCurrentUser());
            return NoContent();
        }
        catch (Exception ex)
        {
            return Failure(ex, "reordering the modules of course", courseId);
        }
    }

    /// <summary>Course-wide assistant instructions and, per module, whether it follows them.</summary>
    [HttpGet("{id}/assistant")]
    public async Task<ActionResult<CourseAssistantDto>> GetAssistant(int id)
    {
        try
        {
            return Ok(ToDto(await _content.GetAssistantAsync(id, _currentUser.GetCurrentUser())));
        }
        catch (Exception ex)
        {
            return Failure(ex, "reading the assistant of course", id);
        }
    }

    /// <summary>Sets (or, with null/blank, clears) the course-wide assistant instructions.</summary>
    [HttpPut("{id}/assistant")]
    public async Task<ActionResult<CourseAssistantDto>> SetAssistant(int id, [FromBody] CourseAssistantRequest? request)
    {
        try
        {
            var view = await _content.SetAssistantAsync(id, request?.Instructions, _currentUser.GetCurrentUser());
            return Ok(ToDto(view));
        }
        catch (Exception ex)
        {
            return Failure(ex, "updating the assistant of course", id);
        }
    }

    private ObjectResult Failure(Exception ex, string action, int courseId)
    {
        switch (ex)
        {
            case ApiErrorException api:
                return StatusCode(api.Status, new { code = api.Code, message = api.Message });
            case KeyNotFoundException:
                return NotFound(new { code = "course_not_found", message = "Disciplina não encontrada." });
            case UnauthorizedAccessException:
                return StatusCode(403, new { code = "forbidden", message = "Você não tem acesso a esta disciplina." });
            default:
                _logger.LogError(ex, "Error {Action} {CourseId}", action, courseId);
                return StatusCode(500, new { code = "server_error", message = "Não foi possível concluir a operação. Tente de novo." });
        }
    }

    private static CourseAssistantDto ToDto(CourseAssistantView view) => new()
    {
        CourseId = view.CourseId,
        Instructions = view.Instructions,
        Modules = view.Modules.Select(m => new CourseAssistantModuleDto
        {
            Id = m.Id,
            Name = m.Name,
            Position = m.Position,
            Instructions = m.Instructions,
            UsesCourseDefault = m.UsesCourseDefault,
            TutorLanguage = m.TutorLanguage,
        }).ToList(),
    };
}
