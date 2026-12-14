using System.Security.Cryptography;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Helpers;

namespace TutoriaApi.Infrastructure.Services;

public class ModuleAccessTokenService : IModuleAccessTokenService
{
    private readonly IModuleAccessTokenRepository _tokenRepository;
    private readonly IModuleRepository _moduleRepository;
    private readonly ICourseRepository _courseRepository;
    private readonly AccessControlHelper _accessControl;
    private readonly IAuditLogService _auditLogService;
    private readonly ICourseAccessService _courseAccess;

    public ModuleAccessTokenService(
        IModuleAccessTokenRepository tokenRepository,
        IModuleRepository moduleRepository,
        ICourseRepository courseRepository,
        AccessControlHelper accessControl,
        IAuditLogService auditLogService,
        ICourseAccessService courseAccess)
    {
        _courseAccess = courseAccess;
        _tokenRepository = tokenRepository;
        _moduleRepository = moduleRepository;
        _courseRepository = courseRepository;
        _accessControl = accessControl;
        _auditLogService = auditLogService;
    }

    /// <summary>
    /// Only staff who may work on the key's discipline (ICourseAccessService) read, create, change or
    /// delete it: the key opens the module's tutor to anyone holding it.
    /// </summary>
    private async Task EnsureModuleAccessAsync(Module? module, int moduleId, User currentUser)
    {
        module ??= await _moduleRepository.GetByIdAsync(moduleId)
            ?? throw new KeyNotFoundException("Module not found");
        var course = module.Course ?? await _courseRepository.GetByIdAsync(module.CourseId)
            ?? throw new KeyNotFoundException("Course not found");
        await _courseAccess.EnsureAccessAsync(course, currentUser);
    }

    public async Task<ModuleAccessTokenDetailViewModel?> GetWithDetailsAsync(int id, User? currentUser = null)
    {
        var token = await _tokenRepository.GetWithDetailsAsync(id);
        if (token == null) return null;
        if (currentUser != null)
            await EnsureModuleAccessAsync(token.Module, token.ModuleId, currentUser);

        return new ModuleAccessTokenDetailViewModel
        {
            Token = token,
            ModuleName = token.Module?.Name,
            CourseName = token.Module?.Course?.Name,
            UniversityName = token.Module?.Course?.University?.Name,
            CreatedByName = token.CreatedBy != null
                ? $"{token.CreatedBy.FirstName} {token.CreatedBy.LastName}"
                : null
        };
    }

    public async Task<(List<ModuleAccessTokenListViewModel> Items, int Total)> GetPagedAsync(
        int? moduleId,
        int? universityId,
        bool? isActive,
        int page,
        int pageSize,
        User? currentUser,
        string? search = null)
    {
        // Get accessible module IDs based on user role
        List<int>? allowedModuleIds = null;

        if (currentUser != null)
        {
            // Manager, Tutor, Platform Coordinator have university-scoped access
            if (currentUser.UserType == UserTypes.Manager ||
                currentUser.UserType == UserTypes.Tutor ||
                currentUser.UserType == UserTypes.PlatformCoordinator)
            {
                // University-scoped roles can access all modules in their university
                var universityModules = await _moduleRepository.GetByUniversityIdAsync(currentUser.UniversityId ?? 0);
                allowedModuleIds = universityModules.Select(m => m.Id).ToList();
            }
            // Legacy: Support old professor with isAdmin flag
            else if (currentUser.UserType == UserTypes.Professor && (currentUser.IsAdmin ?? false))
            {
                // Admin professors can access all modules in their university
                var universityModules = await _moduleRepository.GetByUniversityIdAsync(currentUser.UniversityId ?? 0);
                allowedModuleIds = universityModules.Select(m => m.Id).ToList();
            }
            else if (currentUser.UserType == UserTypes.Professor && !(currentUser.IsAdmin ?? false))
            {
                // Regular professors can only access modules from assigned courses
                var courseIds = await _accessControl.GetProfessorCourseIdsAsync(currentUser.UserId);
                var modules = new List<int>();
                foreach (var courseId in courseIds)
                {
                    var courseModules = await _moduleRepository.GetByCourseIdAsync(courseId);
                    modules.AddRange(courseModules.Select(m => m.Id));
                }
                allowedModuleIds = modules;
            }
            // Super admins can access all (no filtering)
        }

        var (tokens, total) = await _tokenRepository.SearchAsync(
            moduleId,
            universityId,
            isActive,
            page,
            pageSize,
            search,
            allowedModuleIds);

        var viewModels = tokens.Select(t => new ModuleAccessTokenListViewModel
        {
            Token = t,
            ModuleName = t.Module?.Name
        }).ToList();

        return (viewModels, total);
    }

    public async Task<ModuleAccessTokenDetailViewModel> CreateAsync(
        int moduleId,
        string name,
        string? description,
        bool allowChat,
        bool allowFileAccess,
        int? expiresInDays,
        User currentUser)
    {
        // Verify module exists
        var module = await _moduleRepository.GetWithDetailsAsync(moduleId);
        if (module == null)
        {
            throw new KeyNotFoundException("Module not found");
        }
        await EnsureModuleAccessAsync(module, moduleId, currentUser);

        // Generate secure random token (32 bytes = 64 characters base64url)
        // ARCHITECTURE NOTE: This token will be stored in PLAINTEXT in the database.
        // This is intentional - these are API keys (like GitHub PATs) that professors need to view and share.
        // Security is maintained through: revocation, expiry, scope isolation, and rate limiting.
        // See ModuleAccessToken.cs entity for detailed security model documentation.
        var tokenBytes = new byte[32];
        using (var rng = RandomNumberGenerator.Create())
        {
            rng.GetBytes(tokenBytes);
        }
        var generatedToken = Convert.ToBase64String(tokenBytes)
            .Replace("+", "-")
            .Replace("/", "_")
            .Replace("=", "");

        // Calculate expiration date
        DateTime? expiresAt = null;
        if (expiresInDays.HasValue)
        {
            expiresAt = DateTime.UtcNow.AddDays(expiresInDays.Value);
        }

        var token = new ModuleAccessToken
        {
            Token = generatedToken,
            Name = name,
            Description = description,
            ModuleId = moduleId,
            CreatedByProfessorId = currentUser.UserId,
            IsActive = true,
            ExpiresAt = expiresAt,
            AllowChat = allowChat,
            AllowFileAccess = allowFileAccess,
            UsageCount = 0
        };

        var created = await _tokenRepository.AddAsync(token);

        // Get course to retrieve university ID for audit log
        var course = await _courseRepository.GetByIdAsync(module.CourseId);

        // Audit log: Module access token created
        await _auditLogService.LogAsync(
            userId: currentUser.UserId,
            username: currentUser.Username,
            universityId: course?.UniversityId,
            action: "Create",
            entityType: "ModuleAccessToken",
            entityId: created.Id,
            entityName: created.Name,
            changes: null);

        return new ModuleAccessTokenDetailViewModel
        {
            Token = created,
            ModuleName = module.Name,
            CourseName = module.Course?.Name,
            UniversityName = module.Course?.University?.Name
        };
    }

    public async Task<ModuleAccessTokenDetailViewModel> UpdateAsync(
        int id,
        string? name,
        string? description,
        bool? isActive,
        bool? allowChat,
        bool? allowFileAccess,
        User currentUser)
    {
        var token = await _tokenRepository.GetWithDetailsAsync(id);
        if (token == null)
        {
            throw new KeyNotFoundException("Module access token not found");
        }
        await EnsureModuleAccessAsync(token.Module, token.ModuleId, currentUser);

        // Track changes for audit log
        var changes = new Dictionary<string, (object? OldValue, object? NewValue)>();

        // Update fields if provided
        if (!string.IsNullOrWhiteSpace(name) && token.Name != name)
        {
            changes["Name"] = (token.Name, name);
            token.Name = name;
        }

        if (description != null && token.Description != description)
        {
            changes["Description"] = (token.Description, description);
            token.Description = description;
        }

        if (isActive.HasValue && token.IsActive != isActive.Value)
        {
            changes["IsActive"] = (token.IsActive, isActive.Value);
            token.IsActive = isActive.Value;
        }

        if (allowChat.HasValue && token.AllowChat != allowChat.Value)
        {
            changes["AllowChat"] = (token.AllowChat, allowChat.Value);
            token.AllowChat = allowChat.Value;
        }

        if (allowFileAccess.HasValue && token.AllowFileAccess != allowFileAccess.Value)
        {
            changes["AllowFileAccess"] = (token.AllowFileAccess, allowFileAccess.Value);
            token.AllowFileAccess = allowFileAccess.Value;
        }

        token.UpdatedAt = DateTime.UtcNow;
        await _tokenRepository.UpdateAsync(token);

        // Get course to retrieve university ID for audit log
        var module = await _moduleRepository.GetByIdAsync(token.ModuleId);
        var course = module != null ? await _courseRepository.GetByIdAsync(module.CourseId) : null;

        // Audit log: Only log if there were actual changes
        if (changes.Any())
        {
            await _auditLogService.LogAsync(
                userId: currentUser.UserId,
                username: currentUser.Username,
                universityId: course?.UniversityId,
                action: "Update",
                entityType: "ModuleAccessToken",
                entityId: token.Id,
                entityName: token.Name,
                changes: changes);
        }

        return new ModuleAccessTokenDetailViewModel
        {
            Token = token,
            ModuleName = token.Module?.Name,
            CourseName = token.Module?.Course?.Name,
            UniversityName = token.Module?.Course?.University?.Name,
            CreatedByName = token.CreatedBy != null
                ? $"{token.CreatedBy.FirstName} {token.CreatedBy.LastName}"
                : null
        };
    }

    public async Task DeleteAsync(int id, User currentUser)
    {
        var token = await _tokenRepository.GetWithDetailsAsync(id);
        if (token == null)
        {
            throw new KeyNotFoundException("Module access token not found");
        }
        await EnsureModuleAccessAsync(token.Module, token.ModuleId, currentUser);

        // Get course to retrieve university ID for audit log before deletion
        var module = await _moduleRepository.GetByIdAsync(token.ModuleId);
        var course = module != null ? await _courseRepository.GetByIdAsync(module.CourseId) : null;

        await _tokenRepository.DeleteAsync(token);

        // Audit log: Module access token deleted
        await _auditLogService.LogAsync(
            userId: currentUser.UserId,
            username: currentUser.Username,
            universityId: course?.UniversityId,
            action: "Delete",
            entityType: "ModuleAccessToken",
            entityId: token.Id,
            entityName: token.Name,
            changes: null);
    }
}
