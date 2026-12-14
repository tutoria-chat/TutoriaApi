using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using TutoriaApi.Core.DTOs;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.DTOs;
using FileEntity = TutoriaApi.Core.Entities.File;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// Manages Professor AI Agents - personalized AI assistants for professors
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ProfessorAgentsController : ControllerBase
{
    private readonly IProfessorAgentService _professorAgentService;
    private readonly IFileService _fileService;
    private readonly ICurrentUserService _currentUserService;
    private readonly ILogger<ProfessorAgentsController> _logger;

    public ProfessorAgentsController(
        IProfessorAgentService professorAgentService,
        IFileService fileService,
        ICurrentUserService currentUserService,
        ILogger<ProfessorAgentsController> logger)
    {
        _professorAgentService = professorAgentService;
        _fileService = fileService;
        _currentUserService = currentUserService;
        _logger = logger;
    }

    private int GetCurrentUserId()
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(userIdClaim, out var userId))
        {
            throw new UnauthorizedAccessException("User ID claim missing or invalid");
        }
        return userId;
    }

    private string? GetCurrentUserType()
    {
        return User.FindFirst(ClaimTypes.Role)?.Value;
    }

    private bool IsSuperAdmin()
    {
        return GetCurrentUserType() == "super_admin";
    }

    private int? GetCurrentUserUniversityId()
    {
        var universityIdClaim = User.FindFirst("UniversityId")?.Value;
        return int.TryParse(universityIdClaim, out var universityId) ? universityId : null;
    }

    /// <summary>Super admins reach any agent; everyone else only agents of their own institution.</summary>
    private bool CanReachAgent(ProfessorAgent agent)
        => IsSuperAdmin() || (GetCurrentUserUniversityId() is int own && agent.UniversityId == own);

    [HttpGet("my-agent")]
    public async Task<ActionResult<ProfessorAgentDetailDto>> GetMyAgent()
    {
        try
        {
            var userId = GetCurrentUserId();
            var agent = await _professorAgentService.GetByProfessorIdAsync(userId);

            if (agent == null)
                return NotFound(new { message = "Professor agent not found" });

            var tokens = await _professorAgentService.GetTokensByAgentIdAsync(agent.Id);

            return Ok(new ProfessorAgentDetailDto
            {
                Id = agent.Id,
                ProfessorId = agent.ProfessorId,
                UniversityId = agent.UniversityId,
                Name = agent.Name,
                Description = agent.Description,
                SystemPrompt = agent.SystemPrompt,
                OpenAIAssistantId = agent.OpenAIAssistantId,
                OpenAIVectorStoreId = agent.OpenAIVectorStoreId,
                TutorLanguage = agent.TutorLanguage,
                AIModelId = agent.AIModelId,
                IsActive = agent.IsActive,
                Tokens = tokens.Select(t => new ProfessorAgentTokenListDto
                {
                    Id = t.Id,
                    Token = t.Token,
                    ProfessorAgentId = t.ProfessorAgentId,
                    ProfessorId = t.ProfessorId,
                    Name = t.Name,
                    Description = t.Description,
                    AllowChat = t.AllowChat,
                    ExpiresAt = t.ExpiresAt,
                    IsExpired = t.ExpiresAt.HasValue && t.ExpiresAt.Value < DateTime.UtcNow,
                    CreatedAt = t.CreatedAt
                }).ToList(),
                CreatedAt = agent.CreatedAt,
                UpdatedAt = agent.UpdatedAt
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving professor agent");
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpGet]
    [Authorize(Policy = "AdminOrAbove")]
    public async Task<ActionResult<IEnumerable<ProfessorAgentListDto>>> GetAllAgents([FromQuery] int? universityId = null)
    {
        try
        {
            // Institution staff only ever see their own institution (super admins pick one or all).
            if (!IsSuperAdmin())
                universityId = GetCurrentUserUniversityId() ?? -1;
            var agents = await _professorAgentService.GetAllAgentsAsync(universityId);

            var result = agents.Select(a => new ProfessorAgentListDto
            {
                Id = a.Id,
                ProfessorId = a.ProfessorId,
                UniversityId = a.UniversityId,
                Name = a.Name,
                Description = a.Description,
                TutorLanguage = a.TutorLanguage,
                AIModelId = a.AIModelId,
                IsActive = a.IsActive,
                CreatedAt = a.CreatedAt,
                UpdatedAt = a.UpdatedAt
            });

            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving professor agents");
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    /// <summary>
    /// Get all professors with their agent status (for listing in professor table)
    /// </summary>
    [HttpGet("by-professor")]
    [Authorize(Policy = "AdminOrAbove")]
    public async Task<ActionResult<IEnumerable<ProfessorAgentStatusDto>>> GetProfessorAgentStatus([FromQuery] int? universityId = null)
    {
        try
        {
            if (!IsSuperAdmin())
                universityId = GetCurrentUserUniversityId() ?? -1;
            var status = await _professorAgentService.GetProfessorAgentStatusAsync(universityId);
            return Ok(status);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving professor agent status");
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    /// <summary>
    /// Deactivate a professor agent
    /// </summary>
    [HttpPatch("{id}/deactivate")]
    [Authorize(Policy = "AdminOrAbove")]
    public async Task<ActionResult> DeactivateAgent(int id)
    {
        try
        {
            var userId = GetCurrentUserId();
            var userType = GetCurrentUserType() ?? string.Empty;
            var universityId = GetCurrentUserUniversityId();
            await _professorAgentService.DeactivateAgentAsync(id, userId, userType, universityId);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Professor agent not found" });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deactivating professor agent with ID {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    /// <summary>
    /// Activate a professor agent
    /// </summary>
    [HttpPatch("{id}/activate")]
    [Authorize(Policy = "AdminOrAbove")]
    public async Task<ActionResult> ActivateAgent(int id)
    {
        try
        {
            var userId = GetCurrentUserId();
            var userType = GetCurrentUserType() ?? string.Empty;
            var universityId = GetCurrentUserUniversityId();
            await _professorAgentService.ActivateAgentAsync(id, userId, userType, universityId);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Professor agent not found" });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error activating professor agent with ID {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPost]
    [Authorize(Policy = "AdminOrAbove")]
    public async Task<ActionResult<ProfessorAgentDetailDto>> CreateAgent([FromBody] ProfessorAgentCreateRequest request)
    {
        try
        {
            var agent = await _professorAgentService.CreateAgentAsync(
                request.ProfessorId,
                request.Name,
                request.Description,
                request.SystemPrompt,
                request.TutorLanguage,
                request.AIModelId,
                IsSuperAdmin() ? null : GetCurrentUserUniversityId() ?? -1);

            return CreatedAtAction(nameof(GetMyAgent), new ProfessorAgentDetailDto
            {
                Id = agent.Id,
                ProfessorId = agent.ProfessorId,
                UniversityId = agent.UniversityId,
                Name = agent.Name,
                Description = agent.Description,
                SystemPrompt = agent.SystemPrompt,
                TutorLanguage = agent.TutorLanguage,
                AIModelId = agent.AIModelId,
                IsActive = agent.IsActive,
                CreatedAt = agent.CreatedAt,
                UpdatedAt = agent.UpdatedAt
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating professor agent");
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPut("{id}")]
    [Authorize(Policy = "AdminOrAbove")]
    public async Task<ActionResult<ProfessorAgentDetailDto>> UpdateAgent(int id, [FromBody] ProfessorAgentUpdateRequest request)
    {
        try
        {
            var userId = GetCurrentUserId();
            var userType = GetCurrentUserType() ?? string.Empty;
            var universityId = GetCurrentUserUniversityId();

            var agent = await _professorAgentService.UpdateAgentAsync(
                id,
                userId,
                userType,
                universityId,
                request.Name,
                request.Description,
                request.SystemPrompt,
                request.TutorLanguage,
                request.AIModelId,
                request.IsActive);

            return Ok(new ProfessorAgentDetailDto
            {
                Id = agent.Id,
                ProfessorId = agent.ProfessorId,
                UniversityId = agent.UniversityId,
                Name = agent.Name,
                Description = agent.Description,
                SystemPrompt = agent.SystemPrompt,
                TutorLanguage = agent.TutorLanguage,
                AIModelId = agent.AIModelId,
                IsActive = agent.IsActive,
                CreatedAt = agent.CreatedAt,
                UpdatedAt = agent.UpdatedAt
            });
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Professor agent not found" });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(ex, "Validation error updating agent with ID {Id}", id);
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating professor agent with ID {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = "AdminOrAbove")]
    public async Task<ActionResult> DeleteAgent(int id)
    {
        try
        {
            var userId = GetCurrentUserId();
            var userType = GetCurrentUserType() ?? string.Empty;
            var universityId = GetCurrentUserUniversityId();
            await _professorAgentService.DeleteAgentAsync(id, userId, userType, universityId);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Professor agent not found" });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting professor agent with ID {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpGet("{id}/files")]
    public async Task<ActionResult<IEnumerable<FileListDto>>> GetAgentFiles(int id)
    {
        try
        {
            var agent = await _professorAgentService.GetByIdAsync(id);
            if (agent == null || !CanReachAgent(agent))
                return NotFound(new { message = "Professor agent not found" });

            var files = await _fileService.GetProfessorAgentFilesAsync(id);
            var dtos = files.Select(f => new FileListDto
            {
                Id = f.Id,
                Name = f.Name,
                FileType = f.FileType,
                FileName = f.FileName,
                BlobPath = f.BlobPath,
                BlobUrl = f.BlobUrl,
                ContentType = f.ContentType,
                FileSize = f.FileSize,
                ProfessorAgentId = f.ProfessorAgentId,
                IsActive = f.IsActive,
                ProcessingStatus = f.ProcessingStatus,
                CreatedAt = f.CreatedAt,
                UpdatedAt = f.UpdatedAt
            });
            return Ok(dtos);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting files for professor agent {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPost("{id}/files")]
    [RequestSizeLimit(31457280)]
    [RequestFormLimits(MultipartBodyLengthLimit = 31457280)]
    public async Task<ActionResult<FileListDto>> UploadAgentFile(int id, [FromForm] UploadAgentFileRequest request)
    {
        try
        {
            var agent = await _professorAgentService.GetByIdAsync(id);
            if (agent == null || !CanReachAgent(agent))
                return NotFound(new { message = "Professor agent not found" });

            var currentUser = _currentUserService.GetCurrentUser();

            using var stream = request.File.OpenReadStream();
            var file = await _fileService.UploadProfessorAgentFileAsync(
                id,
                agent.UniversityId,
                stream,
                request.File.FileName,
                request.File.ContentType ?? "application/octet-stream",
                request.File.Length,
                request.Name,
                currentUser);

            return Ok(new FileListDto
            {
                Id = file.Id,
                Name = file.Name,
                FileType = file.FileType,
                FileName = file.FileName,
                BlobPath = file.BlobPath,
                BlobUrl = file.BlobUrl,
                ContentType = file.ContentType,
                FileSize = file.FileSize,
                ProfessorAgentId = file.ProfessorAgentId,
                IsActive = file.IsActive,
                ProcessingStatus = file.ProcessingStatus,
                CreatedAt = file.CreatedAt,
                UpdatedAt = file.UpdatedAt
            });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error uploading file to professor agent {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpDelete("{id}/files/{fileId}")]
    public async Task<ActionResult> DeleteAgentFile(int id, int fileId)
    {
        try
        {
            var currentUser = _currentUserService.GetCurrentUser();
            await _fileService.DeleteFileAsync(fileId, currentUser);
            return Ok(new { message = "File deleted successfully" });
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "File not found" });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting file {FileId} from professor agent {Id}", fileId, id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPost("{id}/tokens")]
    public async Task<ActionResult<ProfessorAgentTokenDetailDto>> CreateToken(int id, [FromBody] ProfessorAgentTokenCreateRequest request)
    {
        try
        {
            var userId = GetCurrentUserId();
            var userType = GetCurrentUserType();

            var token = await _professorAgentService.CreateTokenAsync(
                id,
                userId,
                userType ?? string.Empty,
                request.Name,
                request.Description,
                request.AllowChat,
                request.ExpiresAt);

            return Ok(new ProfessorAgentTokenDetailDto
            {
                Id = token.Id,
                Token = token.Token,
                ProfessorAgentId = token.ProfessorAgentId,
                ProfessorId = token.ProfessorId,
                Name = token.Name,
                Description = token.Description,
                AllowChat = token.AllowChat,
                ExpiresAt = token.ExpiresAt,
                IsExpired = false,
                CreatedAt = token.CreatedAt,
                UpdatedAt = token.UpdatedAt
            });
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Professor agent not found" });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating professor agent token");
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }
}
