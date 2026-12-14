using Microsoft.Extensions.Logging;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;

namespace TutoriaApi.Infrastructure.Services;

public class UniversityService : IUniversityService
{
    private readonly IUniversityRepository _universityRepository;
    private readonly IUserUniversityRepository _userUniversityRepository;
    private readonly IAuditLogService _auditLogService;
    private readonly ILogger<UniversityService> _logger;

    public UniversityService(
        IUniversityRepository universityRepository,
        IUserUniversityRepository userUniversityRepository,
        IAuditLogService auditLogService,
        ILogger<UniversityService> logger)
    {
        _universityRepository = universityRepository;
        _userUniversityRepository = userUniversityRepository;
        _auditLogService = auditLogService;
        _logger = logger;
    }

    public async Task<University?> GetByIdAsync(int id)
    {
        return await _universityRepository.GetByIdAsync(id);
    }

    public async Task<bool> SetProfessorCourseCreationAsync(int id, bool allow, User currentUser)
    {
        var allowed = currentUser.UserType == UserTypes.SuperAdmin
            || (currentUser.UserType == UserTypes.Manager && currentUser.UniversityId == id);
        if (!allowed)
            throw new UnauthorizedAccessException("Only the institution's managers can change this setting");

        var university = await _universityRepository.GetByIdAsync(id)
            ?? throw new KeyNotFoundException("University not found");
        var previous = university.AllowProfessorCourseCreation;
        if (previous == allow) return allow;

        await _universityRepository.SetAllowProfessorCourseCreationAsync(id, allow);
        await _auditLogService.LogAsync(currentUser.UserId, currentUser.Username, id,
            "UpdateCourseCreationSetting", "University", id, university.Name,
            new() { ["AllowProfessorCourseCreation"] = (previous, allow) });
        return allow;
    }

    public async Task<List<string>> GetAllowedOriginsAsync(int id, User currentUser)
    {
        EnsureCanManageOrigins(id, currentUser);
        var university = await _universityRepository.GetByIdAsync(id)
            ?? throw new KeyNotFoundException("University not found");
        return OriginNormalizer.NormalizeMany(university.AllowedOrigins);
    }

    public async Task<List<string>> UpdateAllowedOriginsAsync(int id, IEnumerable<string> origins, User currentUser)
    {
        EnsureCanManageOrigins(id, currentUser);
        var university = await _universityRepository.GetByIdAsync(id)
            ?? throw new KeyNotFoundException("University not found");

        var normalized = new List<string>();
        foreach (var raw in origins ?? Enumerable.Empty<string>())
        {
            var n = OriginNormalizer.Normalize(raw);
            if (n != null && !normalized.Contains(n)) normalized.Add(n);
        }

        university.AllowedOrigins = normalized.Count > 0 ? string.Join("\n", normalized) : null;
        university.UpdatedAt = DateTime.UtcNow;
        await _universityRepository.UpdateAsync(university);

        await _auditLogService.LogAsync(
            userId: currentUser.UserId, username: null, universityId: id,
            action: "Update", entityType: "University.TrustedOrigins", entityId: id,
            entityName: university.Name, changes: null);

        _logger.LogInformation("Updated {Count} trusted origins for university {Id}", normalized.Count, id);
        return normalized;
    }

    // super_admin: any; manager / platform_coordinator: their own institution only.
    private static void EnsureCanManageOrigins(int universityId, User currentUser)
    {
        if (currentUser.UserType == UserTypes.SuperAdmin) return;
        if (currentUser.UniversityId == universityId
            && (currentUser.UserType == UserTypes.Manager || currentUser.UserType == UserTypes.PlatformCoordinator))
            return;
        throw new UnauthorizedAccessException("You can only manage trusted addresses for your own institution");
    }

    public async Task<University?> GetWithCoursesAsync(int id)
    {
        return await _universityRepository.GetByIdWithCoursesAsync(id);
    }

    public async Task<(IEnumerable<University> Items, int Total)> GetPagedAsync(string? search, int page, int pageSize)
    {
        return await _universityRepository.SearchAsync(search, page, pageSize);
    }

    public async Task<University> CreateAsync(University university, User currentUser)
    {
        // Validate: Check if university with same name or code already exists
        var nameExists = await _universityRepository.ExistsByNameAsync(university.Name);
        var codeExists = await _universityRepository.ExistsByCodeAsync(university.Code);

        if (nameExists || codeExists)
        {
            throw new InvalidOperationException("University with this name or code already exists");
        }

        var created = await _universityRepository.AddAsync(university);

        // Audit log: University created
        await _auditLogService.LogAsync(
            userId: currentUser.UserId,
            username: currentUser.Username,
            universityId: null,  // Global action
            action: "Create",
            entityType: "University",
            entityId: created.Id,
            entityName: created.Name,
            changes: null);

        return created;
    }

    public async Task<University> UpdateAsync(int id, University university, User currentUser)
    {
        var existing = await _universityRepository.GetByIdAsync(id);
        if (existing == null)
        {
            throw new KeyNotFoundException("University not found");
        }

        // Track changes for audit log
        var changes = new Dictionary<string, (object? OldValue, object? NewValue)>();

        if (existing.Name != university.Name)
            changes["Name"] = (existing.Name, university.Name);

        if (existing.Code != university.Code)
            changes["Code"] = (existing.Code, university.Code);

        if (existing.Description != university.Description)
            changes["Description"] = (existing.Description, university.Description);

        if (existing.ContactEmail != university.ContactEmail)
            changes["ContactEmail"] = (existing.ContactEmail, university.ContactEmail);

        // Apply updates
        existing.Name = university.Name;
        existing.Code = university.Code;
        existing.Description = university.Description;
        existing.Address = university.Address;
        existing.PostalCode = university.PostalCode;
        existing.Street = university.Street;
        existing.StreetNumber = university.StreetNumber;
        existing.Complement = university.Complement;
        existing.Neighborhood = university.Neighborhood;
        existing.City = university.City;
        existing.State = university.State;
        existing.Country = university.Country;
        existing.TaxId = university.TaxId;
        existing.ContactEmail = university.ContactEmail;
        existing.ContactPhone = university.ContactPhone;
        existing.ContactPerson = university.ContactPerson;
        existing.Website = university.Website;
        existing.SubscriptionTier = university.SubscriptionTier;
        existing.IsEnterprise = university.IsEnterprise;
        existing.HasAssignments = university.HasAssignments;
        existing.HasAIQuizzes = university.HasAIQuizzes;
        if (existing.HasExams != university.HasExams)
            changes["HasExams"] = (existing.HasExams, university.HasExams);
        existing.HasTutorChat = university.HasTutorChat;
        existing.HasExams = university.HasExams;
        existing.DailyChatMessageLimit = Math.Clamp(university.DailyChatMessageLimit, 1, 1000);
        existing.MaxCourses = university.MaxCourses;
        existing.MaxModules = university.MaxModules;
        existing.MaxStudents = university.MaxStudents;

        _logger.LogInformation(
            "UpdateAsync university {Id}: HasAssignments incoming={Incoming}, tracked={Tracked}",
            id, university.HasAssignments, existing.HasAssignments);

        await _universityRepository.UpdateAsync(existing);

        // Belt-and-suspenders: also write the feature flags via direct SQL so EF
        // change-tracking quirks can never silently drop these columns from the UPDATE.
        var rows = await _universityRepository.SetHasAssignmentsAsync(id, university.HasAssignments);
        _logger.LogInformation(
            "SetHasAssignmentsAsync university {Id}: value={Value}, rows affected={Rows}",
            id, university.HasAssignments, rows);
        await _universityRepository.SetHasAIQuizzesAsync(id, university.HasAIQuizzes);
        await _universityRepository.SetHasTutorChatAsync(id, university.HasTutorChat, existing.DailyChatMessageLimit);
        await _universityRepository.SetHasExamsAsync(id, university.HasExams);

        // Audit log: Only log if there were actual changes
        if (changes.Any())
        {
            await _auditLogService.LogAsync(
                userId: currentUser.UserId,
                username: currentUser.Username,
                universityId: null,
                action: "Update",
                entityType: "University",
                entityId: existing.Id,
                entityName: existing.Name,
                changes: changes);
        }

        return existing;
    }

    public async Task DeleteAsync(int id, User currentUser)
    {
        var university = await _universityRepository.GetByIdAsync(id);
        if (university == null)
        {
            throw new KeyNotFoundException("University not found");
        }

        // Clean up junction table entries before deleting the university
        await _userUniversityRepository.RemoveAllForUniversityAsync(id);

        await _universityRepository.DeleteAsync(university);

        // Audit log: University deleted
        await _auditLogService.LogAsync(
            userId: currentUser.UserId,
            username: currentUser.Username,
            universityId: null,
            action: "Delete",
            entityType: "University",
            entityId: university.Id,
            entityName: university.Name,
            changes: null);
    }

    public async Task<int> GetProfessorsCountAsync(int universityId)
    {
        return await _universityRepository.GetProfessorsCountAsync(universityId);
    }

    public async Task<int> GetModulesCountByCourseAsync(int courseId)
    {
        return await _universityRepository.GetModulesCountByCourseAsync(courseId);
    }

    public async Task<int> GetAssignedProfessorsCountByCourseAsync(int courseId)
    {
        return await _universityRepository.GetAssignedProfessorsCountByCourseAsync(courseId);
    }

    public async Task<int> GetStudentsCountByCourseAsync(int courseId)
    {
        return await _universityRepository.GetStudentsCountByCourseAsync(courseId);
    }

    public async Task<UniversityWithCoursesViewModel?> GetUniversityWithDetailsAsync(int id)
    {
        // Get university with courses - EXPLICITLY filtered by navigation property
        var university = await _universityRepository.GetByIdWithCoursesAsync(id);

        if (university == null)
        {
            return null;
        }

        // CRITICAL: Validate that all courses actually belong to this university
        // This is a safety check in case of data corruption
        var validCourses = university.Courses
            .Where(c => c.UniversityId == id)
            .ToList();

        // Get professor count for this university
        var professorsCount = await _universityRepository.GetProfessorsCountAsync(id);

        // Build course view models with counts
        var courseViewModels = new List<CourseViewModel>();
        foreach (var course in validCourses)
        {
            var modulesCount = await _universityRepository.GetModulesCountByCourseAsync(course.Id);
            var courseProfessorsCount = await _universityRepository.GetAssignedProfessorsCountByCourseAsync(course.Id);
            var studentsCount = await _universityRepository.GetStudentsCountByCourseAsync(course.Id);

            courseViewModels.Add(new CourseViewModel
            {
                Course = course,
                ModulesCount = modulesCount,
                ProfessorsCount = courseProfessorsCount,
                StudentsCount = studentsCount
            });
        }

        return new UniversityWithCoursesViewModel
        {
            University = university,
            ProfessorsCount = professorsCount,
            Courses = courseViewModels
        };
    }
}
