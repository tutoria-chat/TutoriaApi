using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Web.API.DTOs;

namespace TutoriaApi.Web.API.Controllers;

[ApiController]
[Route("api/universities")]
[Authorize] // Default: All authenticated users can read
public class UniversitiesController : ControllerBase
{
    private readonly IUniversityService _universityService;
    private readonly IStudentService _studentService;
    private readonly ICurrentUserService _currentUserService;
    private readonly IUniversityPersonalizationService _personalizationService;
    private readonly IMajorService _majorService;
    private readonly IGradingModeService _gradingModeService;
    private readonly IUniversityContractService _contractService;
    private readonly ILogger<UniversitiesController> _logger;

    public UniversitiesController(
        IUniversityService universityService,
        IStudentService studentService,
        ICurrentUserService currentUserService,
        IUniversityPersonalizationService personalizationService,
        IMajorService majorService,
        IGradingModeService gradingModeService,
        IUniversityContractService contractService,
        ILogger<UniversitiesController> logger)
    {
        _universityService = universityService;
        _studentService = studentService;
        _currentUserService = currentUserService;
        _personalizationService = personalizationService;
        _majorService = majorService;
        _gradingModeService = gradingModeService;
        _contractService = contractService;
        _logger = logger;
    }

    [HttpGet]
    public async Task<ActionResult<PaginatedResponse<UniversityDto>>> GetUniversities(
        [FromQuery] int page = 1,
        [FromQuery] int size = 10,
        [FromQuery] string? search = null)
    {
        if (page < 1) page = 1;
        if (size < 1) size = 10;
        if (size > 100) size = 100;

        // Tenant isolation: non-super-admin users only see their own university
        var currentUser = _currentUserService.GetCurrentUser();
        if (currentUser.UserType != "super_admin" && currentUser.UniversityId.HasValue)
        {
            var university = await _universityService.GetByIdAsync(currentUser.UniversityId.Value);
            if (university == null)
            {
                return Ok(new PaginatedResponse<UniversityDto>
                {
                    Items = new List<UniversityDto>(),
                    Total = 0, Page = page, Size = size, Pages = 0
                });
            }

            // Load personalization separately (GetByIdAsync doesn't eager-load it)
            var personalization = await _personalizationService.GetByUniversityIdAsync(university.Id);

            var own = MapToDto(university, personalization);
            await WithPricingModesAsync(new List<UniversityDto> { own }, currentUser);

            return Ok(new PaginatedResponse<UniversityDto>
            {
                Items = new List<UniversityDto> { own },
                Total = 1, Page = 1, Size = size, Pages = 1
            });
        }

        var (items, total) = await _universityService.GetPagedAsync(search, page, size);

        // Personalization is already included via SearchAsync's Include(u => u.Personalization)
        var dtos = items.Select(u => MapToDto(u)).ToList();
        await WithPricingModesAsync(dtos, currentUser);

        return Ok(new PaginatedResponse<UniversityDto>
        {
            Items = dtos,
            Total = total,
            Page = page,
            Size = size,
            Pages = (int)Math.Ceiling(total / (double)size)
        });
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<UniversityWithCoursesDto>> GetUniversity(int id)
    {
        // Tenant isolation: non-super-admin users can only view their own university
        var currentUser = _currentUserService.GetCurrentUser();
        if (currentUser.UserType != "super_admin" && currentUser.UniversityId.HasValue && currentUser.UniversityId.Value != id)
        {
            return NotFound(new { message = "University not found" });
        }

        var viewModel = await _universityService.GetUniversityWithDetailsAsync(id);

        if (viewModel == null)
        {
            return NotFound(new { message = "University not found" });
        }

        // Get student count for this university
        var studentsCount = await _studentService.GetStudentCountByUniversityAsync(viewModel.University.Id);
        var majors = await _majorService.GetByUniversityAsync(viewModel.University.Id);

        // Map view model to DTO
        var dto = new UniversityWithCoursesDto
        {
            Id = viewModel.University.Id,
            Name = viewModel.University.Name,
            Code = viewModel.University.Code,
            Description = viewModel.University.Description,
            Address = viewModel.University.Address,
            // Individual address fields
            PostalCode = viewModel.University.PostalCode,
            Street = viewModel.University.Street,
            StreetNumber = viewModel.University.StreetNumber,
            Complement = viewModel.University.Complement,
            Neighborhood = viewModel.University.Neighborhood,
            City = viewModel.University.City,
            State = viewModel.University.State,
            Country = viewModel.University.Country,
            TaxId = viewModel.University.TaxId,
            ContactEmail = viewModel.University.ContactEmail,
            ContactPhone = viewModel.University.ContactPhone,
            ContactPerson = viewModel.University.ContactPerson,
            Website = viewModel.University.Website,
            SubscriptionTier = viewModel.University.SubscriptionTier,
            IsEnterprise = viewModel.University.IsEnterprise,
            HasAssignments = viewModel.University.HasAssignments,
            HasAIQuizzes = viewModel.University.HasAIQuizzes,
            HasTutorChat = viewModel.University.HasTutorChat,
            HasExams = viewModel.University.HasExams,
            AllowProfessorCourseCreation = viewModel.University.AllowProfessorCourseCreation,
            DailyChatMessageLimit = viewModel.University.DailyChatMessageLimit,
            InstitutionType = viewModel.University.InstitutionType,
            GradingMode = viewModel.University.GradingMode,
            MaxCourses = viewModel.University.MaxCourses,
            MaxModules = viewModel.University.MaxModules,
            MaxStudents = viewModel.University.MaxStudents,
            CreatedAt = viewModel.University.CreatedAt,
            UpdatedAt = viewModel.University.UpdatedAt,
            ProfessorsCount = viewModel.ProfessorsCount,
            CoursesCount = viewModel.Courses.Count,
            StudentsCount = studentsCount,
            Courses = viewModel.Courses.Select(c => new CourseDetailDto
            {
                Id = c.Course.Id,
                Name = c.Course.Name,
                Code = c.Course.Code,
                Description = c.Course.Description,
                UniversityId = c.Course.UniversityId,
                UniversityName = viewModel.University.Name,
                AssistantInstructions = c.Course.AssistantInstructions,
                ModulesCount = c.ModulesCount,
                ProfessorsCount = c.ProfessorsCount,
                StudentsCount = c.StudentsCount,
                CreatedAt = c.Course.CreatedAt,
                UpdatedAt = c.Course.UpdatedAt
            }).ToList(),
            Majors = majors.Select(m => new MajorDto
            {
                Id = m.Id,
                UniversityId = m.UniversityId,
                Name = m.Name,
                CreatedAt = m.CreatedAt,
            }).ToList()
        };

        try
        {
            var modes = await _contractService.GetModesAsync(new[] { dto.Id }, currentUser);
            if (modes.TryGetValue(dto.Id, out var mode))
            {
                dto.PricingMode = mode.Mode;
                dto.HasContract = mode.HasContract;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the pricing mode of university {Id}", id);
        }

        return Ok(dto);
    }

    [HttpPost]
    [Authorize(Policy = "SuperAdminOnly")]
    public async Task<ActionResult<UniversityDto>> CreateUniversity([FromBody] UniversityCreateRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        try
        {
            var university = new University
            {
                Name = request.Name,
                Code = request.Code,
                Description = request.Description,
                Address = request.Address,
                PostalCode = request.PostalCode,
                Street = request.Street,
                StreetNumber = request.StreetNumber,
                Complement = request.Complement,
                Neighborhood = request.Neighborhood,
                City = request.City,
                State = request.State,
                Country = request.Country,
                TaxId = request.TaxId,
                ContactEmail = request.ContactEmail,
                ContactPhone = request.ContactPhone,
                ContactPerson = request.ContactPerson,
                Website = request.Website,
                SubscriptionTier = request.SubscriptionTier,
                IsEnterprise = request.IsEnterprise,
                HasAssignments = request.HasAssignments,
                HasAIQuizzes = request.HasAIQuizzes,
                HasTutorChat = request.HasTutorChat,
                HasExams = request.HasExams,
                DailyChatMessageLimit = request.DailyChatMessageLimit,
                MaxCourses = request.MaxCourses,
                MaxModules = request.MaxModules,
                MaxStudents = request.MaxStudents,
            };

            var created = await _universityService.CreateAsync(university, _currentUserService.GetCurrentUser());
            _logger.LogInformation("Created university {Name} with ID {Id}", created.Name, created.Id);

            // Seed the standard Majors list so the institution starts with sensible defaults.
            try { await _majorService.SeedDefaultsAsync(created.Id); }
            catch (Exception ex) { _logger.LogWarning(ex, "Failed to seed default majors for university {Id}", created.Id); }

            return CreatedAtAction(nameof(GetUniversity), new { id = created.Id }, MapToDto(created));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating university");
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpPut("{id}")]
    [Authorize(Policy = "SuperAdminOnly")]
    public async Task<ActionResult<UniversityDto>> UpdateUniversity(int id, [FromBody] UniversityUpdateRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        try
        {
            // Fields left out of the request keep their current value (a PUT must never switch a
            // module off or reset a limit just because the field was not sent).
            var existing = await _universityService.GetByIdAsync(id);
            if (existing == null)
                return NotFound(new { message = "University not found" });

            var updated = await _universityService.UpdateAsync(id, new University
            {
                Name = string.IsNullOrWhiteSpace(request.Name) ? existing.Name : request.Name,
                Code = string.IsNullOrWhiteSpace(request.Code) ? existing.Code : request.Code,
                Description = request.Description,
                Address = request.Address,
                PostalCode = request.PostalCode,
                Street = request.Street,
                StreetNumber = request.StreetNumber,
                Complement = request.Complement,
                Neighborhood = request.Neighborhood,
                City = request.City,
                State = request.State,
                Country = request.Country,
                TaxId = request.TaxId,
                ContactEmail = request.ContactEmail,
                ContactPhone = request.ContactPhone,
                ContactPerson = request.ContactPerson,
                Website = request.Website,
                SubscriptionTier = request.SubscriptionTier ?? existing.SubscriptionTier,
                IsEnterprise = request.IsEnterprise ?? existing.IsEnterprise,
                HasAssignments = request.HasAssignments ?? existing.HasAssignments,
                HasAIQuizzes = request.HasAIQuizzes ?? existing.HasAIQuizzes,
                HasTutorChat = request.HasTutorChat ?? existing.HasTutorChat,
                HasExams = request.HasExams ?? existing.HasExams,
                DailyChatMessageLimit = request.DailyChatMessageLimit ?? existing.DailyChatMessageLimit,
                MaxCourses = request.MaxCourses,
                MaxModules = request.MaxModules,
                MaxStudents = request.MaxStudents,
            }, _currentUserService.GetCurrentUser());

            _logger.LogInformation("Updated university {Name} with ID {Id}", updated.Name, updated.Id);

            return Ok(MapToDto(updated));
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "University not found" });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    [HttpDelete("{id}")]
    [Authorize(Policy = "SuperAdminOnly")]
    public async Task<ActionResult> DeleteUniversity(int id)
    {
        try
        {
            await _universityService.DeleteAsync(id, _currentUserService.GetCurrentUser());
            _logger.LogInformation("Deleted university with ID {Id}", id);
            return Ok(new { message = "University deleted successfully" });
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "University not found" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    /// <summary>Get the institution's grading-assistant mode (super_admin).</summary>
    [HttpGet("{id}/grading-mode")]
    [Authorize(Policy = "SuperAdminOnly")]
    public async Task<ActionResult<GradingModeResponse>> GetGradingMode(int id)
    {
        try
        {
            var state = await _gradingModeService.GetAsync(id, _currentUserService.GetCurrentUser());
            return Ok(ToResponse(state));
        }
        catch (KeyNotFoundException) { return NotFound(new { message = "University not found" }); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting grading mode for university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    /// <summary>
    /// Change the institution's grading-assistant mode (super_admin, audit-logged).
    /// Score mode (AI-suggested grades) needs a contract reference; at a MEC institution it also
    /// needs the institution's safeguards attestation and runs as "guarded score".
    /// </summary>
    [HttpPut("{id}/grading-mode")]
    [Authorize(Policy = "SuperAdminOnly")]
    public async Task<ActionResult<GradingModeResponse>> UpdateGradingMode(int id, [FromBody] GradingModeUpdateRequest request)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        try
        {
            var state = await _gradingModeService.SetAsync(
                id, request.InstitutionType, request.GradingMode, request.ContractRef,
                _currentUserService.GetCurrentUser(),
                request.Attestation == null ? null : new ScoreAttestation(
                    request.Attestation.SignatoryName ?? "", request.Attestation.SignatoryRole ?? "",
                    request.Attestation.ImpactAssessment, request.Attestation.DataProtectionReport,
                    request.Attestation.StudentsInformed, request.Attestation.ContestChannel,
                    request.Attestation.HumanDecision));
            return Ok(ToResponse(state));
        }
        catch (ArgumentException ex) { return BadRequest(new { message = ex.Message }); }
        catch (KeyNotFoundException) { return NotFound(new { message = "University not found" }); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating grading mode for university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    private static GradingModeResponse ToResponse(GradingModeState s) => new()
    {
        UniversityId = s.UniversityId,
        InstitutionType = s.InstitutionType,
        GradingMode = s.GradingMode,
        ChangedAt = s.ChangedAt,
        ChangedByUserId = s.ChangedByUserId,
        ContractRef = s.ContractRef,
        EducationInstitution = s.EducationInstitution,
        GuardedScore = s.GuardedScore,
        Attestation = s.Attestation == null ? null : new ScoreAttestationDto
        {
            SignatoryName = s.Attestation.Attestation.SignatoryName,
            SignatoryRole = s.Attestation.Attestation.SignatoryRole,
            ImpactAssessment = s.Attestation.Attestation.ImpactAssessment,
            DataProtectionReport = s.Attestation.Attestation.DataProtectionReport,
            StudentsInformed = s.Attestation.Attestation.StudentsInformed,
            ContestChannel = s.Attestation.Attestation.ContestChannel,
            HumanDecision = s.Attestation.Attestation.HumanDecision,
            AttestedAt = s.Attestation.AttestedAt,
            AttestedByUserId = s.Attestation.AttestedByUserId,
        },
    };

    /// <summary>Get the institution's trusted web addresses (CORS allowlist).</summary>
    [HttpGet("{id}/trusted-origins")]
    [Authorize(Policy = "AdminOrAbove")]
    public async Task<ActionResult> GetTrustedOrigins(int id)
    {
        try
        {
            var currentUser = _currentUserService.GetCurrentUser();
            var origins = await _universityService.GetAllowedOriginsAsync(id, currentUser);
            return Ok(new { origins });
        }
        catch (KeyNotFoundException) { return NotFound(new { message = "University not found" }); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting trusted origins for university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    /// <summary>Replace the institution's trusted web addresses (manager or super_admin).</summary>
    [HttpPut("{id}/trusted-origins")]
    [Authorize(Policy = "AdminOrAbove")]
    public async Task<ActionResult> UpdateTrustedOrigins(int id, [FromBody] TrustedOriginsUpdateRequest request)
    {
        try
        {
            var currentUser = _currentUserService.GetCurrentUser();
            var origins = await _universityService.UpdateAllowedOriginsAsync(id, request.Origins ?? new(), currentUser);
            return Ok(new { origins });
        }
        catch (KeyNotFoundException) { return NotFound(new { message = "University not found" }); }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating trusted origins for university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    /// <summary>
    /// Whether professors of the institution may create disciplines (they are assigned to the ones they
    /// create). Managers of that institution or super admins; audit-logged.
    /// </summary>
    [HttpPut("{id:int}/settings/course-creation")]
    public async Task<IActionResult> SetCourseCreationSetting(int id, [FromBody] CourseCreationSettingRequest request)
    {
        try
        {
            var allow = await _universityService.SetProfessorCourseCreationAsync(id, request.Allow,
                _currentUserService.GetCurrentUser());
            return Ok(new { allowProfessorCourseCreation = allow });
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(403, new { code = "forbidden", message = "Só gestores da instituição podem alterar esta configuração." });
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { code = "university_not_found", message = "Instituição não encontrada." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error changing the course-creation setting of university {Id}", id);
            return StatusCode(500, new { code = "server_error", message = "Não foi possível salvar. Tente de novo." });
        }
    }

    /// <summary>Get widget personalization for a university (public — used by widget)</summary>
    [HttpGet("{id}/personalization")]
    [AllowAnonymous]
    public async Task<ActionResult> GetPersonalization(int id)
    {
        try
        {
            var p = await _personalizationService.GetByUniversityIdAsync(id);
            if (p == null)
                return Ok(new { primaryColor = (string?)null, secondaryColor = (string?)null, defaultTheme = "auto", bubbleOpacity = (int?)null });

            return Ok(new
            {
                primaryColor = p.PrimaryColor,
                secondaryColor = p.SecondaryColor,
                defaultTheme = p.DefaultTheme,
                bubbleOpacity = p.BubbleOpacity
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting personalization for university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    /// <summary>Upsert widget personalization for a university (manager or super_admin)</summary>
    [HttpPut("{id}/personalization")]
    [Authorize(Policy = "AdminOrAbove")]
    public async Task<ActionResult> UpsertPersonalization(int id, [FromBody] UniversityAppearanceUpdateRequest request)
    {
        try
        {
            var currentUser = _currentUserService.GetCurrentUser();
            var result = await _personalizationService.UpsertAsync(
                id,
                request.WidgetPrimaryColor,
                request.WidgetSecondaryColor,
                request.WidgetDefaultTheme,
                request.WidgetBubbleOpacity,
                currentUser.UserId,
                currentUser.UserType,
                currentUser.UniversityId);

            return Ok(new
            {
                primaryColor = result.PrimaryColor,
                secondaryColor = result.SecondaryColor,
                defaultTheme = result.DefaultTheme,
                bubbleOpacity = result.BubbleOpacity,
                updatedAt = result.UpdatedAt
            });
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "University not found" });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error upserting personalization for university {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    // ── Private helpers ──────────────────────────────────────────────────────

    /// <summary>Adds each institution's pricing mode (from its active contract; no contract = per student).</summary>
    private async Task WithPricingModesAsync(List<UniversityDto> dtos, User currentUser)
    {
        if (dtos.Count == 0) return;
        try
        {
            var modes = await _contractService.GetModesAsync(dtos.Select(d => d.Id).ToList(), currentUser);
            foreach (var dto in dtos)
            {
                if (!modes.TryGetValue(dto.Id, out var mode)) continue;
                dto.PricingMode = mode.Mode;
                dto.HasContract = mode.HasContract;
            }
        }
        catch (Exception ex)
        {
            // A label must never break the list: fall back to the default mode.
            _logger.LogWarning(ex, "Could not read pricing modes for the university list");
        }
    }

    /// <summary>
    /// Maps a University entity to a UniversityDto.
    /// Pass <paramref name="personalization"/> explicitly when the entity was fetched without
    /// eager-loading the Personalization navigation property (e.g. GetByIdAsync).
    /// When fetched via SearchAsync (which includes Personalization), omit the parameter.
    /// </summary>
    private static UniversityDto MapToDto(University u, UniversityPersonalization? personalization = null)
    {
        var p = personalization ?? u.Personalization;
        return new UniversityDto
        {
            Id = u.Id,
            Name = u.Name,
            Code = u.Code,
            Description = u.Description,
            Address = u.Address,
            PostalCode = u.PostalCode,
            Street = u.Street,
            StreetNumber = u.StreetNumber,
            Complement = u.Complement,
            Neighborhood = u.Neighborhood,
            City = u.City,
            State = u.State,
            Country = u.Country,
            TaxId = u.TaxId,
            ContactEmail = u.ContactEmail,
            ContactPhone = u.ContactPhone,
            ContactPerson = u.ContactPerson,
            Website = u.Website,
            SubscriptionTier = u.SubscriptionTier,
            IsEnterprise = u.IsEnterprise,
            HasAssignments = u.HasAssignments,
            HasAIQuizzes = u.HasAIQuizzes,
            HasTutorChat = u.HasTutorChat,
            HasExams = u.HasExams,
            AllowProfessorCourseCreation = u.AllowProfessorCourseCreation,
            DailyChatMessageLimit = u.DailyChatMessageLimit,
            InstitutionType = u.InstitutionType,
            GradingMode = u.GradingMode,
            MaxCourses = u.MaxCourses,
            MaxModules = u.MaxModules,
            MaxStudents = u.MaxStudents,
            CreatedAt = u.CreatedAt,
            UpdatedAt = u.UpdatedAt,
            WidgetPrimaryColor = p?.PrimaryColor,
            WidgetSecondaryColor = p?.SecondaryColor,
            WidgetDefaultTheme = p?.DefaultTheme,
            WidgetBubbleOpacity = p?.BubbleOpacity,
        };
    }
}
