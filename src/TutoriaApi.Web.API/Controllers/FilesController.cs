using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.DTOs;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// Manages file uploads and storage for module content with multi-tenant access control.
/// </summary>
[ApiController]
[Route("api/files")]
[Authorize(Policy = "ProfessorOrAbove")]
public class FilesController : ControllerBase
{
    private readonly IFileService _fileService;
    private readonly ICurrentUserService _currentUserService;
    private readonly ISqsMessagingService _sqsMessagingService;
    private readonly ICourseContentService _courseContentService;
    private readonly ILogger<FilesController> _logger;

    public FilesController(
        IFileService fileService,
        ICurrentUserService currentUserService,
        ISqsMessagingService sqsMessagingService,
        ICourseContentService courseContentService,
        ILogger<FilesController> logger)
    {
        _fileService = fileService;
        _currentUserService = currentUserService;
        _sqsMessagingService = sqsMessagingService;
        _courseContentService = courseContentService;
        _logger = logger;
    }

    [HttpGet]
    public async Task<ActionResult<PaginatedResponse<FileListDto>>> GetFiles(
        [FromQuery] int page = 1,
        [FromQuery] int size = 10,
        [FromQuery] int? moduleId = null,
        [FromQuery] string? search = null)
    {
        if (page < 1) page = 1;
        if (size < 1) size = 10;
        if (size > 100) size = 100;

        try
        {
            var (items, total) = await _fileService.GetPagedFilesAsync(
                moduleId,
                search,
                page,
                size,
                _currentUserService.GetCurrentUser());

            var dtos = items.Select(f => new FileListDto
            {
                Id = f.Id,
                Name = f.Name,
                FileType = f.FileType,
                FileName = f.FileName,
                BlobPath = f.BlobPath,
                BlobUrl = f.BlobUrl,
                ContentType = f.ContentType,
                FileSize = f.FileSize,
                ModuleId = f.ModuleId,
                ModuleName = f.Module?.Name,
                IsActive = f.IsActive,
                ProcessingStatus = f.ProcessingStatus,
                OpenAIFileId = f.OpenAIFileId,
                AnthropicFileId = f.AnthropicFileId,
                // Video/Transcription fields
                SourceType = f.SourceType,
                SourceUrl = f.SourceUrl,
                TranscriptionStatus = f.TranscriptionStatus,
                TranscriptWordCount = f.TranscriptWordCount,
                VideoDurationSeconds = f.VideoDurationSeconds,
                TranscriptedAt = f.TranscriptedAt,
                CreatedAt = f.CreatedAt,
                UpdatedAt = f.UpdatedAt
            }).ToList();

            return Ok(new PaginatedResponse<FileListDto>
            {
                Items = dtos,
                Total = total,
                Page = page,
                Size = size,
                Pages = (int)Math.Ceiling(total / (double)size)
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving files");
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<FileDetailDto>> GetFile(int id)
    {
        try
        {
            var viewModel = await _fileService.GetFileWithDetailsAsync(id, _currentUserService.GetCurrentUser());

            if (viewModel == null)
            {
                return NotFound(new { message = "File not found" });
            }

            var file = viewModel.File;

            return Ok(new FileDetailDto
            {
                Id = file.Id,
                Name = file.Name,
                FileType = file.FileType,
                FileName = file.FileName,
                BlobPath = file.BlobPath,
                BlobUrl = file.BlobUrl,
                BlobContainer = file.BlobContainer,
                ContentType = file.ContentType,
                FileSize = file.FileSize,
                ModuleId = file.ModuleId,
                ModuleName = viewModel.ModuleName,
                CourseId = file.Module?.CourseId,
                CourseName = viewModel.CourseName,
                UniversityId = file.Module?.Course?.UniversityId,
                UniversityName = viewModel.UniversityName,
                IsActive = file.IsActive,
                ProcessingStatus = file.ProcessingStatus,
                OpenAIFileId = file.OpenAIFileId,
                AnthropicFileId = file.AnthropicFileId,
                // Video/Transcription fields
                SourceType = file.SourceType,
                SourceUrl = file.SourceUrl,
                TranscriptionStatus = file.TranscriptionStatus,
                TranscriptLanguage = file.TranscriptLanguage,
                TranscriptWordCount = file.TranscriptWordCount,
                VideoDurationSeconds = file.VideoDurationSeconds,
                TranscriptedAt = file.TranscriptedAt,
                CreatedAt = file.CreatedAt,
                UpdatedAt = file.UpdatedAt
            });
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Unauthorized access attempt to file {FileId}", id);
            return Forbid();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving file {FileId}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPost]
    [RequestSizeLimit(31457280)] // 30 MB limit for file uploads (30 * 1024 * 1024)
    [RequestFormLimits(MultipartBodyLengthLimit = 31457280)]
    public async Task<ActionResult<FileDetailDto>> UploadFile([FromForm] UploadFileRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            using var stream = request.File.OpenReadStream();
            var file = await _fileService.UploadFileAsync(
                request.ModuleId,
                stream,
                request.File.FileName,
                request.File.ContentType ?? "application/octet-stream",
                request.File.Length,
                request.Name,
                _currentUserService.GetCurrentUser());

            _logger.LogInformation("Uploaded file {FileName} for module {ModuleId}", file.FileName, request.ModuleId);

            // Enqueue text extraction job — tutoria-worker picks it up via SQS
            _ = Task.Run(async () =>
            {
                try
                {
                    await _sqsMessagingService.SendExtractionJobAsync(file.Id, request.ModuleId);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to enqueue extraction job for file {FileId}", file.Id);
                }
            });

            // Get full details for response
            var viewModel = await _fileService.GetFileWithDetailsAsync(file.Id, _currentUserService.GetCurrentUser());

            return CreatedAtAction(nameof(GetFile), new { id = file.Id }, new FileDetailDto
            {
                Id = file.Id,
                FileName = file.FileName,
                BlobPath = file.BlobPath,
                ContentType = file.ContentType,
                FileSize = file.FileSize,
                ModuleId = file.ModuleId,
                ModuleName = viewModel?.ModuleName,
                CourseId = file.Module?.CourseId,
                CourseName = viewModel?.CourseName,
                UniversityId = file.Module?.Course?.UniversityId,
                UniversityName = viewModel?.UniversityName,
                OpenAIFileId = file.OpenAIFileId,
                IsActive = file.IsActive,
                ProcessingStatus = file.ProcessingStatus,
                // ErrorMessage removed: null,
                CreatedAt = file.CreatedAt,
                UpdatedAt = file.UpdatedAt
            });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Unauthorized upload attempt to module {ModuleId}", request.ModuleId);
            return Forbid();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to upload file {FileName} for module {ModuleId}", request.Name, request.ModuleId);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPut("{id}")]
    public async Task<ActionResult<FileDetailDto>> UpdateFile(int id, [FromBody] UpdateFileRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            var file = await _fileService.UpdateFileAsync(id, request.FileName, _currentUserService.GetCurrentUser());

            return Ok(new FileDetailDto
            {
                Id = file.Id,
                FileName = file.FileName,
                BlobPath = file.BlobPath,
                ContentType = file.ContentType,
                FileSize = file.FileSize,
                ModuleId = file.ModuleId,
                ModuleName = file.Module?.Name,
                OpenAIFileId = file.OpenAIFileId,
                IsActive = file.IsActive,
                ProcessingStatus = file.ProcessingStatus,
                // ErrorMessage removed: null,
                CreatedAt = file.CreatedAt,
                UpdatedAt = file.UpdatedAt
            });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Unauthorized update attempt for file {FileId}", id);
            return Forbid();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating file {FileId}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpDelete("{id}")]
    public async Task<ActionResult> DeleteFile(int id)
    {
        try
        {
            await _fileService.DeleteFileAsync(id, _currentUserService.GetCurrentUser());

            _logger.LogInformation("Deleted file with ID {Id}", id);

            return Ok(new { message = "File deleted successfully" });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Unauthorized delete attempt for file {FileId}", id);
            return Forbid();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting file {FileId}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpGet("{id}/download")]
    public async Task<ActionResult> DownloadFile(int id)
    {
        try
        {
            var downloadUrl = await _fileService.GetDownloadUrlAsync(id, _currentUserService.GetCurrentUser());

            // Return JSON with download URL for frontend to handle (camelCase for consistency)
            return Ok(new { downloadUrl });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Unauthorized download attempt for file {FileId}", id);
            return Forbid();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate download URL for file {FileId}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPut("{id}/status")]
    [Authorize(Policy = "AdminOrAbove")]
    public async Task<ActionResult<FileDetailDto>> UpdateFileStatus(
        int id,
        [FromBody] UpdateFileStatusRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            if (!await _fileService.CanUserAccessFileAsync(id, _currentUserService.GetCurrentUser()))
            {
                return NotFound(new { message = "File not found" });
            }

            var file = await _fileService.UpdateFileStatusAsync(
                id,
                request.IsActive ? "active" : "inactive",
                null, // ErrorMessage removed
                request.OpenAIFileId);

            _logger.LogInformation("Updated file status for {FileName} to {Status}", file.FileName, file.IsActive);

            return Ok(new FileDetailDto
            {
                Id = file.Id,
                FileName = file.FileName,
                BlobPath = file.BlobPath,
                ContentType = file.ContentType,
                FileSize = file.FileSize,
                ModuleId = file.ModuleId,
                ModuleName = file.Module?.Name,
                OpenAIFileId = file.OpenAIFileId,
                IsActive = file.IsActive,
                ProcessingStatus = file.ProcessingStatus,
                // ErrorMessage removed: null,
                CreatedAt = file.CreatedAt,
                UpdatedAt = file.UpdatedAt
            });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating file status for file {FileId}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    /// <summary>
    /// Re-queues this one file: text extraction, or the transcription of a YouTube file. Its status goes back
    /// to pending. Staff who can work on the file's course only.
    /// </summary>
    /// <response code="200">The file, now pending.</response>
    /// <response code="503"><c>reprocess_unavailable</c>: the job queue refused it; nothing changed.</response>
    [HttpPost("{id}/reprocess")]
    public async Task<ActionResult<FileDetailDto>> ReprocessFile(int id)
    {
        try
        {
            var file = await _courseContentService.ReprocessFileAsync(id, _currentUserService.GetCurrentUser());
            return Ok(new FileDetailDto
            {
                Id = file.Id,
                Name = file.Name,
                FileType = file.FileType,
                FileName = file.FileName,
                BlobPath = file.BlobPath,
                BlobUrl = file.BlobUrl,
                BlobContainer = file.BlobContainer,
                ContentType = file.ContentType,
                FileSize = file.FileSize,
                ModuleId = file.ModuleId,
                ModuleName = file.Module?.Name,
                CourseId = file.Module?.CourseId,
                CourseName = file.Module?.Course?.Name,
                UniversityId = file.Module?.Course?.UniversityId,
                UniversityName = file.Module?.Course?.University?.Name,
                IsActive = file.IsActive,
                ProcessingStatus = file.ProcessingStatus,
                OpenAIFileId = file.OpenAIFileId,
                AnthropicFileId = file.AnthropicFileId,
                SourceType = file.SourceType,
                SourceUrl = file.SourceUrl,
                TranscriptionStatus = file.TranscriptionStatus,
                TranscriptLanguage = file.TranscriptLanguage,
                TranscriptWordCount = file.TranscriptWordCount,
                VideoDurationSeconds = file.VideoDurationSeconds,
                TranscriptedAt = file.TranscriptedAt,
                CreatedAt = file.CreatedAt,
                UpdatedAt = file.UpdatedAt
            });
        }
        catch (ApiErrorException ex)
        {
            return StatusCode(ex.Status, new { code = ex.Code, message = ex.Message });
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { code = "file_not_found", message = "Arquivo não encontrado." });
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(403, new { code = "forbidden", message = "Você não tem acesso a esta disciplina." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error reprocessing file {FileId}", id);
            return StatusCode(500, new { code = "server_error", message = "Não foi possível reprocessar o arquivo. Tente de novo." });
        }
    }
}
