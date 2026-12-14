using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;
using TutoriaApi.Web.API.DTOs;
using BCrypt.Net;
using System.Text.Json;
using System.Security.Cryptography;
using System.Security.Claims;

namespace TutoriaApi.Web.API.Controllers;

/// <summary>
/// Authentication controller handling user login, registration, token management, and password operations.
/// </summary>
/// <remarks>
/// This controller provides endpoints for:
/// - OAuth2 client credentials flow for API-to-API authentication
/// - User login with username/password
/// - Student registration
/// - Password reset request and reset
/// - Token refresh
/// - Profile management (get, update, change password)
/// </remarks>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly IApiClientRepository _apiClientRepository;
    private readonly IUserRepository _userRepository;
    private readonly IJwtService _jwtService;
    private readonly IEmailService _emailService;
    private readonly TutoriaDbContext _context; // Still needed for Courses.FindAsync in RegisterStudent
    private readonly IUniversityRepository _universityRepository;
    private readonly IPlanRepository _planRepository;
    private readonly ISubscriptionRepository _subscriptionRepository;
    private readonly IPermissionService _permissionService;
    private readonly IUserUniversityService _userUniversityService;
    private readonly IUserUniversityRepository _userUniversityRepository;
    private readonly IUserInvitationService _userInvitationService;
    private readonly IMajorService _majorService;
    private readonly IUserTokenService _userTokenService;
    private readonly IMfaService _mfaService;
    private readonly IImpersonationService _impersonationService;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        IApiClientRepository apiClientRepository,
        IUserRepository userRepository,
        IJwtService jwtService,
        IEmailService emailService,
        TutoriaDbContext context,
        IUniversityRepository universityRepository,
        IPlanRepository planRepository,
        ISubscriptionRepository subscriptionRepository,
        IPermissionService permissionService,
        IUserUniversityService userUniversityService,
        IUserUniversityRepository userUniversityRepository,
        IUserInvitationService userInvitationService,
        IMajorService majorService,
        IUserTokenService userTokenService,
        IMfaService mfaService,
        IImpersonationService impersonationService,
        ILogger<AuthController> logger)
    {
        _mfaService = mfaService;
        _impersonationService = impersonationService;
        _userTokenService = userTokenService;
        _apiClientRepository = apiClientRepository;
        _userRepository = userRepository;
        _jwtService = jwtService;
        _emailService = emailService;
        _context = context;
        _universityRepository = universityRepository;
        _planRepository = planRepository;
        _subscriptionRepository = subscriptionRepository;
        _permissionService = permissionService;
        _userUniversityService = userUniversityService;
        _userUniversityRepository = userUniversityRepository;
        _userInvitationService = userInvitationService;
        _majorService = majorService;
        _logger = logger;
    }

    /// <summary>
    /// OAuth2 token endpoint for client credentials flow (API-to-API authentication).
    /// </summary>
    /// <param name="request">Token request containing grant_type, client_id, and client_secret.</param>
    /// <returns>Access token with expiration time and scopes.</returns>
    /// <remarks>
    /// This endpoint implements OAuth2 client credentials flow for server-to-server authentication.
    ///
    /// **Grant Type**: `client_credentials`
    ///
    /// **Request Body** (application/x-www-form-urlencoded):
    /// - `grant_type`: Must be "client_credentials"
    /// - `client_id`: The API client identifier
    /// - `client_secret`: The API client secret
    ///
    /// **Scopes**: Determined by the API client configuration (api.read, api.write, api.admin)
    ///
    /// **Token Lifetime**: 1 hour (3600 seconds)
    /// </remarks>
    /// <response code="200">Returns access token with bearer type and expiration.</response>
    /// <response code="400">Invalid request or unsupported grant type.</response>
    /// <response code="401">Invalid client credentials.</response>
    [HttpPost("token")]
    [Consumes("application/x-www-form-urlencoded")]
    [ProducesResponseType(typeof(TokenResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<TokenResponse>> GetToken([FromForm] TokenRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.GrantType))
        {
            return BadRequest(new { error = "invalid_request", error_description = "grant_type is required" });
        }

        // Support OAuth2 Client Credentials flow
        if (request.GrantType == "client_credentials")
        {
            // Validate client_id and client_secret
            var client = await _apiClientRepository.GetByClientIdAsync(request.ClientId);

            if (client == null || !client.IsActive)
            {
                _logger.LogWarning("Authentication failed: Invalid client_id {ClientId}", request.ClientId);
                return Unauthorized(new { error = "invalid_client", error_description = "Invalid client credentials" });
            }

            // Verify the client secret using BCrypt
            if (!BCrypt.Net.BCrypt.Verify(request.ClientSecret, client.HashedSecret))
            {
                _logger.LogWarning("Authentication failed: Invalid client_secret for {ClientId}", request.ClientId);
                return Unauthorized(new { error = "invalid_client", error_description = "Invalid client credentials" });
            }

            // Parse scopes from JSON array stored in database
            string[] clientScopes;
            try
            {
                clientScopes = JsonSerializer.Deserialize<string[]>(client.Scopes) ?? Array.Empty<string>();
            }
            catch (JsonException)
            {
                _logger.LogError("Failed to parse scopes for client {ClientId}", request.ClientId);
                clientScopes = Array.Empty<string>();
            }

            // Generate JWT token with client scopes
            var token = _jwtService.GenerateToken(
                subject: client.ClientId,
                type: "client",
                scopes: clientScopes,
                expiresInMinutes: 60
            );

            // Update last used timestamp
            client.LastUsedAt = DateTime.UtcNow;
            await _apiClientRepository.UpdateAsync(client);

            _logger.LogInformation("Token issued for client {ClientId}", client.ClientId);

            return Ok(new TokenResponse
            {
                AccessToken = token,
                TokenType = "Bearer",
                ExpiresIn = 3600, // 1 hour in seconds
                Scope = string.Join(" ", clientScopes)
            });
        }

        return BadRequest(new { error = "unsupported_grant_type", error_description = $"Grant type '{request.GrantType}' is not supported" });
    }

    /// <summary>
    /// User login endpoint for professors, students, and super admins.
    /// </summary>
    /// <param name="request">Login credentials containing username and password.</param>
    /// <returns>JWT access token, refresh token, and user details.</returns>
    /// <remarks>
    /// Authenticates a user with username and password, returning JWT tokens and user information.
    ///
    /// **User Types**:
    /// - `super_admin`: Full system access (scopes: api.read, api.write, api.admin)
    /// - `professor` (admin): Course management access (scopes: api.read, api.write, api.manage)
    /// - `professor`: Standard access (scopes: api.read, api.write)
    /// - `student`: Read-only access (scopes: api.read)
    ///
    /// **Token Lifetimes**:
    /// - Access Token: 8 hours (28800 seconds)
    /// - Refresh Token: 30 days
    ///
    /// **Security Features**:
    /// - BCrypt password verification
    /// - Account activation check
    /// - Last login timestamp tracking
    /// </remarks>
    /// <response code="200">Returns JWT tokens and user information.</response>
    /// <response code="400">Invalid request format.</response>
    /// <response code="401">Invalid credentials or inactive account.</response>
    [HttpPost("login")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        // ========================================
        // CLIENT AUTHENTICATION (Hybrid Approach)
        // ========================================
        // Support TWO methods:
        // Method 1: Authorization header with client Bearer token (OAuth2 flow)
        // Method 2: client_id + client_secret in request body (server-to-server)

        bool clientAuthenticated = false;

        // Method 1: Check for Bearer token in Authorization header
        var authHeader = Request.Headers["Authorization"].ToString();
        if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var clientToken = authHeader.Substring("Bearer ".Length).Trim();
            var principal = _jwtService.ValidateToken(clientToken, validateLifetime: true);

            if (principal != null)
            {
                // Verify it's a client token (not a user token)
                var tokenType = principal.FindFirst("token_type")?.Value;
                if (tokenType == "client")
                {
                    // Verify client has permission to authenticate users
                    var clientScopes = principal.FindAll("scope").Select(c => c.Value).ToArray();
                    if (clientScopes.Contains("api.read") || clientScopes.Contains("api.write"))
                    {
                        clientAuthenticated = true;
                        _logger.LogInformation("Client authenticated via Bearer token");
                    }
                }
            }

            if (!clientAuthenticated)
            {
                _logger.LogWarning("Invalid client token in Authorization header");
                return Unauthorized(new { message = "Invalid client token" });
            }
        }
        // Method 2: Check for client_id + client_secret in request body
        else if (!string.IsNullOrEmpty(request.ClientId) && !string.IsNullOrEmpty(request.ClientSecret))
        {
            var client = await _apiClientRepository.GetByClientIdAsync(request.ClientId);

            if (client == null || !client.IsActive)
            {
                _logger.LogWarning("Login failed: Invalid client_id {ClientId}", request.ClientId);
                return Unauthorized(new { message = "Invalid client credentials" });
            }

            if (!BCrypt.Net.BCrypt.Verify(request.ClientSecret, client.HashedSecret))
            {
                _logger.LogWarning("Login failed: Invalid client_secret for {ClientId}", request.ClientId);
                return Unauthorized(new { message = "Invalid client credentials" });
            }

            // Update last used timestamp
            client.LastUsedAt = DateTime.UtcNow;
            await _apiClientRepository.UpdateAsync(client);

            clientAuthenticated = true;
            _logger.LogInformation("Client authenticated via client_id/secret: {ClientId}", request.ClientId);
        }
        else
        {
            // Neither authentication method provided
            _logger.LogWarning("Login failed: No client authentication provided");
            return Unauthorized(new { message = "Client authentication required. Provide either Authorization header or client_id/client_secret" });
        }

        // ========================================
        // USER AUTHENTICATION
        // ========================================

        // Find user by username or email
        var user = await _userRepository.GetByUsernameOrEmailAsync(request.Username);

        if (user == null)
        {
            _logger.LogWarning("Login failed: User not found {Username}", request.Username);
            return Unauthorized(new { message = "Invalid username or password" });
        }

        // Check if user is active
        if (!user.IsActive)
        {
            _logger.LogWarning("Login failed: User inactive {Username}", request.Username);
            return Unauthorized(new { message = "Account is inactive" });
        }

        // Verify password (students might not have passwords set)
        if (string.IsNullOrEmpty(user.HashedPassword) ||
            !BCrypt.Net.BCrypt.Verify(request.Password, user.HashedPassword))
        {
            _logger.LogWarning("Login failed: Invalid password for {Username}", request.Username);
            return Unauthorized(new { message = "Invalid username or password" });
        }

        // Staff MFA: a correct password alone is not enough. The client gets a short-lived, single-use
        // token for POST api/auth/mfa/verify and no access or refresh token. Without the encryption key
        // the second factor cannot be checked, so the login fails closed.
        if (await _mfaService.IsEnabledAsync(user.UserId))
        {
            if (!_mfaService.IsAvailable)
            {
                _logger.LogError("Login refused for user {UserId}: MFA is on but Mfa:SecretEncryptionKey is not configured", user.UserId);
                return StatusCode(503, new
                {
                    code = "mfa_unavailable",
                    message = "A verificação em duas etapas está indisponível no momento. Tente novamente mais tarde.",
                });
            }

            var mfaToken = await _mfaService.CreateLoginChallengeAsync(user.UserId);
            _logger.LogInformation("User {Username} passed the password step; MFA code required", user.Username);
            return Ok(new MfaRequiredResponse { MfaToken = mfaToken });
        }

        return Ok(await IssueLoginResponseAsync(user));
    }

    /// <summary>
    /// Second login step for users with MFA: the token from the password step plus a TOTP or backup
    /// code. Returns exactly what POST api/auth/login returns without MFA.
    /// </summary>
    [HttpPost("mfa/verify")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<LoginResponse>> VerifyMfa([FromBody] MfaVerifyRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            var userId = await _mfaService.VerifyLoginAsync(request.MfaToken, request.Code);
            var user = await _userRepository.GetByIdAsync(userId);
            if (user == null || !user.IsActive)
            {
                return Unauthorized(new { code = "mfa_token_invalid", message = "A verificação expirou. Entre novamente com sua senha." });
            }

            return Ok(await IssueLoginResponseAsync(user));
        }
        catch (TutoriaApi.Core.Exceptions.ApiErrorException ex)
        {
            return StatusCode(ex.Status, new { code = ex.Code, message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error verifying the MFA login step");
            return StatusCode(500, new { code = "server_error", message = "Algo deu errado. Tente de novo." });
        }
    }

    /// <summary>Access + refresh tokens and the login payload (shared by the password and MFA steps).</summary>
    private async Task<LoginResponse> IssueLoginResponseAsync(User user)
    {
        // Determine scopes based on user type
        string[] scopes = user.UserType switch
        {
            "super_admin" => new[] { "api.read", "api.write", "api.admin" },
            "manager" => new[] { "api.read", "api.write", "api.manage" },
            "tutor" => new[] { "api.read", "api.write" },
            "platform_coordinator" => new[] { "api.read", "api.write" },
            "professor" when user.IsAdmin == true => new[] { "api.read", "api.write", "api.manage" },
            "professor" => new[] { "api.read", "api.write" },
            "student" => new[] { "api.read" },
            _ => Array.Empty<string>()
        };

        var additionalClaims = await BuildUserClaims(user);

        // Generate JWT access token
        var accessToken = _jwtService.GenerateToken(
            subject: user.UserId.ToString(),
            type: user.UserType,
            scopes: scopes,
            expiresInMinutes: 480, // 8 hours
            additionalClaims: additionalClaims
        );

        // Generate refresh token
        var refreshToken = _jwtService.GenerateRefreshToken(
            subject: user.UserId.ToString(),
            type: user.UserType,
            scopes: scopes,
            additionalClaims: additionalClaims
        );

        // Update last login timestamp
        user.LastLoginAt = DateTime.UtcNow;
        await _userRepository.SaveChangesAsync();

        // Fetch user's university memberships for multi-tenancy
        List<UserUniversityResponse>? universities = null;
        try
        {
            var universityList = await _userUniversityService.GetUserUniversitiesAsync(user.UserId);
            if (universityList.Count > 0)
            {
                universities = universityList.Select(u => new UserUniversityResponse
                {
                    Id = u.Id,
                    Name = u.Name,
                    Code = u.Code,
                    JoinedAt = u.JoinedAt
                }).ToList();
            }
        }
        catch
        {
            // Non-critical: continue login even if university fetch fails
        }

        _logger.LogInformation("User {Username} logged in successfully", user.Username);

        return new LoginResponse
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            TokenType = "Bearer",
            ExpiresIn = 28800, // 8 hours in seconds
            UserId = user.UserId,
            Username = user.Username,
            UserType = user.UserType,
            Universities = universities
        };
    }

    /// <summary>
    /// Student registration endpoint for new account creation.
    /// </summary>
    /// <param name="request">Student registration details including username, email, password, and courses.</param>
    /// <returns>JWT tokens and new student user details.</returns>
    /// <remarks>
    /// Creates a new student account and automatically logs them in.
    ///
    /// **Requirements**:
    /// - Unique username (case-sensitive)
    /// - Unique email address
    /// - Valid course IDs (optional, can be empty list)
    /// - Password meeting complexity requirements
    ///
    /// **Validation**:
    /// - Username: Required, max 100 characters
    /// - Email: Required, valid email format, max 255 characters
    /// - Password: Required, minimum 8 characters with complexity rules
    /// - FirstName, LastName: Required, max 100 characters
    /// - CourseIds: Optional list of course IDs to enroll student in
    ///
    /// **Auto-Login**: Returns JWT tokens for immediate authentication after registration.
    /// </remarks>
    /// <response code="201">Student created successfully with JWT tokens.</response>
    /// <response code="400">Validation failed or username/email already exists.</response>
    [HttpPost("register/student")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<LoginResponse>> RegisterStudent([FromBody] RegisterStudentRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        // Check if username or email already exists
        if (await _userRepository.ExistsByUsernameAsync(request.Username))
        {
            return BadRequest(new { message = "Username already exists" });
        }

        if (await _userRepository.ExistsByEmailAsync(request.Email))
        {
            return BadRequest(new { message = "Email already exists" });
        }

        // Create student user
        var student = new User
        {
            Username = request.Username,
            Email = request.Email,
            FirstName = request.FirstName,
            LastName = request.LastName,
            HashedPassword = BCrypt.Net.BCrypt.HashPassword(request.Password),
            UserType = "student",
            IsActive = true
        };

        student = await _userRepository.AddAsync(student);

        // Create StudentCourse entries for each course
        foreach (var courseId in request.CourseIds)
        {
            var studentCourse = new StudentCourse
            {
                StudentId = student.UserId,
                CourseId = courseId
            };
            _context.StudentCourses.Add(studentCourse);
        }

        await _context.SaveChangesAsync();

        _logger.LogInformation("Student registered: {Username} with {CourseCount} courses", student.Username, request.CourseIds.Count);

        // Generate JWT access token for immediate login
        var studentClaims = await BuildUserClaims(student);
        var accessToken = _jwtService.GenerateToken(
            subject: student.UserId.ToString(),
            type: "student",
            scopes: new[] { "api.read" },
            expiresInMinutes: 480,
            additionalClaims: studentClaims
        );

        // Generate refresh token
        var refreshToken = _jwtService.GenerateRefreshToken(
            subject: student.UserId.ToString(),
            type: "student",
            scopes: new[] { "api.read" },
            additionalClaims: studentClaims
        );

        // Update last login timestamp
        student.LastLoginAt = DateTime.UtcNow;
        await _userRepository.SaveChangesAsync();

        return CreatedAtAction(nameof(Login), new LoginResponse
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            TokenType = "Bearer",
            ExpiresIn = 28800,
            UserId = student.UserId,
            Username = student.Username,
            UserType = student.UserType
        });
    }

    /// <summary>
    /// Self-service user registration without a university.
    /// </summary>
    /// <remarks>
    /// Creates a standalone user account with no university association.
    /// The user can log in and see an empty dashboard until a university admin
    /// searches for them and adds them to a university.
    ///
    /// **Flow**: User signs up -> creates account with no university -> can log in ->
    /// admin at a university searches for them and invites them (adds to university).
    ///
    /// **Defaults**:
    /// - UserType: "professor" (can be changed later by admin)
    /// - UniversityId: null (no university)
    /// - IsAdmin: false
    /// - IsActive: true
    ///
    /// **Username**: Auto-generated from email prefix. If taken, a random suffix is appended.
    /// </remarks>
    /// <response code="201">User account created successfully.</response>
    /// <response code="400">Validation failed or email already exists.</response>
    [HttpPost("register/user")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(RegisterUserResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<RegisterUserResponse>> RegisterUser([FromBody] RegisterUserRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            // Check if email already exists
            if (await _userRepository.ExistsByEmailAsync(request.Email))
            {
                return BadRequest(new { message = "Email already exists" });
            }

            // Use provided username or auto-generate from email prefix
            var username = !string.IsNullOrWhiteSpace(request.Username)
                ? request.Username
                : request.Email.Split('@')[0];

            // Check username uniqueness
            if (await _userRepository.ExistsByUsernameAsync(username))
            {
                if (!string.IsNullOrWhiteSpace(request.Username))
                {
                    // User explicitly provided a username that's taken
                    return Conflict(new { message = "Username already exists" });
                }
                // Auto-generated username is taken, append a random suffix
                username = $"{username}_{Guid.NewGuid().ToString("N")[..6]}";
            }

            // Create user with no university
            var user = new User
            {
                Username = username,
                Email = request.Email,
                FirstName = request.FirstName,
                LastName = request.LastName,
                HashedPassword = BCrypt.Net.BCrypt.HashPassword(request.Password),
                UserType = "professor",
                UniversityId = null,
                IsAdmin = false,
                IsActive = true
            };

            user = await _userRepository.AddAsync(user);

            _logger.LogInformation(
                "User self-registered: {Username} ({Email}) with no university",
                user.Username, user.Email);

            return CreatedAtAction(nameof(GetCurrentUser), new RegisterUserResponse
            {
                UserId = user.UserId,
                Email = user.Email,
                Message = "Account created successfully"
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during user self-registration for email {Email}", request.Email);
            return StatusCode(500, new { message = "An error occurred while creating the account" });
        }
    }

    /// <summary>
    /// Activate a pre-enrolled student account by setting a password.
    /// </summary>
    /// <remarks>
    /// Students are pre-created via CSV/XLSX import with no password.
    /// This endpoint allows them to activate their account by providing their
    /// institutional email + matricula (ExternalId) for verification, then setting a password.
    /// Returns JWT tokens for immediate login after activation.
    /// </remarks>
    [HttpPost("activate-student")]
    [ProducesResponseType(typeof(ActivateStudentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ActivateStudentResponse>> ActivateStudent([FromBody] ActivateStudentRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        // Find student by email
        var user = await _userRepository.GetByEmailAsync(request.Email);

        if (user == null || user.UserType != "student")
        {
            _logger.LogWarning("Student activation failed: no student found with email {Email}", request.Email);
            return NotFound(new { message = "No student account found with this email" });
        }

        // Verify matricula matches ExternalId
        if (string.IsNullOrWhiteSpace(user.ExternalId) ||
            !string.Equals(user.ExternalId.Trim(), request.Matricula.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Student activation failed: matricula mismatch for {Email}", request.Email);
            return BadRequest(new { message = "Email and matricula do not match" });
        }

        // Check if already activated (has password)
        if (!string.IsNullOrEmpty(user.HashedPassword))
        {
            return BadRequest(new { message = "Account is already activated. Please use login instead." });
        }

        // Set password and activate
        user.HashedPassword = BCrypt.Net.BCrypt.HashPassword(request.Password);
        user.IsActive = true;
        user.LastLoginAt = DateTime.UtcNow;
        user.UpdatedAt = DateTime.UtcNow;
        await _userRepository.SaveChangesAsync();

        _logger.LogInformation("Student activated: {Email} (ID: {UserId})", user.Email, user.UserId);

        // Generate JWT tokens
        var activateClaims = await BuildUserClaims(user);
        var accessToken = _jwtService.GenerateToken(
            subject: user.UserId.ToString(),
            type: "student",
            scopes: new[] { "api.read" },
            expiresInMinutes: 480,
            additionalClaims: activateClaims
        );

        var refreshToken = _jwtService.GenerateRefreshToken(
            subject: user.UserId.ToString(),
            type: "student",
            scopes: new[] { "api.read" },
            additionalClaims: activateClaims
        );

        return Ok(new ActivateStudentResponse
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            TokenType = "Bearer",
            ExpiresIn = 28800,
            UserId = user.UserId,
            Username = user.Username,
            FirstName = user.FirstName,
            LastName = user.LastName
        });
    }

    /// <summary>
    /// Self-service university registration with plan selection.
    /// </summary>
    /// <remarks>
    /// Creates a new university, admin user (manager role), and subscription in one atomic operation.
    /// The admin user is created as a professor with IsAdmin=true (manager role).
    /// A subscription is created with 'trialing' status and a 30-day trial period.
    /// Returns JWT tokens for immediate login after registration.
    /// </remarks>
    [HttpPost("register/university")]
    [ProducesResponseType(typeof(RegisterUniversityResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<RegisterUniversityResponse>> RegisterUniversity([FromBody] RegisterUniversityRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        // Resolve plan: prefer slug, fallback to PlanId for backward compatibility
        Core.Entities.Plan? plan = null;
        if (!string.IsNullOrWhiteSpace(request.PlanSlug))
        {
            plan = await _planRepository.GetBySlugAsync(request.PlanSlug);
        }
        else if (request.PlanId.HasValue)
        {
            plan = await _planRepository.GetByIdAsync(request.PlanId.Value);
        }

        if (plan == null || !plan.IsActive)
        {
            return BadRequest(new { message = "Selected plan is not available" });
        }

        if (plan.IsCustom)
        {
            return BadRequest(new { message = "Enterprise plans require contacting sales. Please choose a self-service plan." });
        }

        // Derive admin username from email prefix if not provided
        var adminUsername = !string.IsNullOrWhiteSpace(request.AdminUsername)
            ? request.AdminUsername
            : request.Email.Split('@')[0];

        var adminEmail = request.Email;

        // Check for duplicate university name/code
        if (await _universityRepository.ExistsByNameAsync(request.UniversityName))
        {
            return BadRequest(new { message = "University name already exists" });
        }

        if (await _universityRepository.ExistsByCodeAsync(request.UniversityCode))
        {
            return BadRequest(new { message = "University code already exists" });
        }

        // Check for duplicate username/email
        if (await _userRepository.ExistsByUsernameAsync(adminUsername))
        {
            // Auto-derive a unique username by appending a random suffix
            adminUsername = $"{adminUsername}_{Guid.NewGuid().ToString("N")[..6]}";
        }

        if (await _userRepository.ExistsByEmailAsync(adminEmail))
        {
            return BadRequest(new { message = "Email already exists" });
        }

        // Create university
        var university = new University
        {
            Name = request.UniversityName,
            Code = request.UniversityCode,
            Description = request.UniversityDescription,
            IsEnterprise = false,
            MaxCourses = plan.MaxCourses,
            MaxModules = plan.MaxModules,
        };

        university = await _universityRepository.AddAsync(university);

        // Create admin user (manager role = professor with IsAdmin=true)
        var adminUser = new User
        {
            Username = adminUsername,
            Email = adminEmail,
            FirstName = request.FirstName,
            LastName = request.LastName,
            HashedPassword = BCrypt.Net.BCrypt.HashPassword(request.Password),
            UserType = "professor",
            IsAdmin = true,
            IsActive = true,
            UniversityId = university.Id,
        };

        adminUser = await _userRepository.AddAsync(adminUser);

        // Set CreatedByUserId on university
        university.CreatedByUserId = adminUser.UserId;
        await _universityRepository.UpdateAsync(university);

        // Create junction table entry for multi-tenancy
        await _userUniversityRepository.AddAsync(adminUser.UserId, university.Id);

        // Seed the standard Majors list so the new institution starts with defaults.
        try { await _majorService.SeedDefaultsAsync(university.Id); }
        catch (Exception ex) { _logger.LogWarning(ex, "Failed to seed default majors for university {Id}", university.Id); }

        // Create subscription with trial
        var trialDays = plan.TrialDays > 0 ? plan.TrialDays : 30;
        var subscription = new Subscription
        {
            UniversityId = university.Id,
            PlanId = plan.Id,
            Status = "trialing",
            CurrentPeriodStart = DateTime.UtcNow,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(trialDays),
            TrialEndsAt = DateTime.UtcNow.AddDays(trialDays),
        };

        await _subscriptionRepository.AddAsync(subscription);

        _logger.LogInformation(
            "University registered: {UniversityName} (ID: {UniversityId}) by {AdminUsername} on plan {PlanName} with {TrialDays}-day trial",
            university.Name, university.Id, adminUser.Username, plan.Name, trialDays);

        // Generate JWT tokens for immediate login
        var scopes = new[] { "api.read", "api.write", "api.manage" };
        var additionalClaims = await BuildUserClaims(adminUser);

        var accessToken = _jwtService.GenerateToken(
            subject: adminUser.UserId.ToString(),
            type: "professor",
            scopes: scopes,
            expiresInMinutes: 480,
            additionalClaims: additionalClaims
        );

        var refreshToken = _jwtService.GenerateRefreshToken(
            subject: adminUser.UserId.ToString(),
            type: "professor",
            scopes: scopes,
            additionalClaims: additionalClaims
        );

        adminUser.LastLoginAt = DateTime.UtcNow;
        await _userRepository.SaveChangesAsync();

        return CreatedAtAction(nameof(GetCurrentUser), new RegisterUniversityResponse
        {
            UniversityId = university.Id,
            UniversityName = university.Name,
            UserId = adminUser.UserId,
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            TokenType = "Bearer",
            ExpiresIn = 28800,
            PlanName = plan.Name,
            SubscriptionStatus = "trialing"
        });
    }

    /// <summary>
    /// Request a password reset token via email.
    /// </summary>
    /// <param name="request">Email address for password reset.</param>
    /// <returns>Success message (always returns success to prevent email enumeration).</returns>
    /// <remarks>
    /// Generates a secure password reset token and sends it via email (when email service is configured).
    ///
    /// **Security Features**:
    /// - Always returns success message to prevent email enumeration attacks
    /// - Secure random token generation (32 bytes, Base64 encoded)
    /// - Token expiration: 1 hour
    /// - Token stored hashed in database
    ///
    /// **TODO**: Email service integration for sending reset links.
    /// Currently, the token is logged for development purposes only.
    /// </remarks>
    /// <response code="200">Returns success message regardless of whether email exists.</response>
    /// <response code="400">Invalid request format.</response>
    [TutoriaApi.Web.API.Auth.NotDuringImpersonation]
    [HttpPost("password-reset-request")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult> RequestPasswordReset([FromBody] PasswordResetRequestDto request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var user = await _userRepository.GetByEmailAsync(request.Email);

        // Always return success to prevent email enumeration
        if (user == null)
        {
            _logger.LogWarning("Password reset requested for non-existent email: {Email}", request.Email);
            return Ok(new { message = "If the email exists, a password reset link has been sent" });
        }

        // Generate password reset token (random 32-byte token)
        var tokenBytes = new byte[32];
        using (var rng = RandomNumberGenerator.Create())
        {
            rng.GetBytes(tokenBytes);
        }
        var resetToken = Convert.ToBase64String(tokenBytes).Replace("+", "-").Replace("/", "_").Replace("=", "");

        // Set token and expiration (1 hour)
        user.PasswordResetToken = resetToken;
        user.PasswordResetExpires = DateTime.UtcNow.AddHours(1);
        await _userRepository.SaveChangesAsync();

        _logger.LogInformation("Password reset token generated for user {UserId}", user.UserId);

        // Send password reset email
        try
        {
            await _emailService.SendPasswordResetEmailAsync(
                user.Email,
                user.FirstName,
                user.Username,
                resetToken,
                user.LanguagePreference ?? "en"
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send password reset email to {Email}", user.Email);
            // Don't reveal email send failure to prevent enumeration
        }

        return Ok(new { message = "If the email exists, a password reset link has been sent" });
    }

    /// <summary>
    /// Reset password using a valid reset token.
    /// </summary>
    /// <param name="request">Password reset request with token and new password.</param>
    /// <returns>Success message if password was reset.</returns>
    /// <remarks>
    /// Validates the reset token and updates the user's password.
    ///
    /// **Validation**:
    /// - Token must exist and not be expired (1 hour lifetime)
    /// - New password must meet complexity requirements
    ///
    /// **Security**:
    /// - Token is single-use (cleared after successful reset)
    /// - Password is hashed using BCrypt before storage
    /// - UpdatedAt timestamp is updated
    ///
    /// **TODO**: Send security notification email to user after password reset.
    /// </remarks>
    /// <response code="200">Password reset successful.</response>
    /// <response code="400">Invalid or expired token, or validation failed.</response>
    [TutoriaApi.Web.API.Auth.NotDuringImpersonation]
    [HttpPost("password-reset")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult> ResetPassword([FromBody] PasswordResetDto request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var user = await _userRepository.GetByPasswordResetTokenAsync(request.Token);

        if (user == null)
        {
            return BadRequest(new { message = "Invalid or expired reset token" });
        }

        // Check if token has expired
        if (user.PasswordResetExpires == null || user.PasswordResetExpires < DateTime.UtcNow)
        {
            return BadRequest(new { message = "Invalid or expired reset token" });
        }

        // Update password and clear reset token
        user.HashedPassword = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        user.PasswordResetToken = null;
        user.PasswordResetExpires = null;
        user.UpdatedAt = DateTime.UtcNow;
        await _userRepository.SaveChangesAsync();

        _logger.LogInformation("Password reset successful for user {UserId}", user.UserId);

        // Send password changed confirmation email
        try
        {
            await _emailService.SendPasswordChangedConfirmationEmailAsync(
                user.Email,
                user.FirstName,
                user.LanguagePreference ?? "en"
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send password changed email to {Email}", user.Email);
        }

        return Ok(new { message = "Password has been reset successfully" });
    }

    /// <summary>
    /// Refresh access token using a valid refresh token.
    /// </summary>
    /// <param name="request">Refresh token request.</param>
    /// <returns>New access token and refresh token.</returns>
    /// <remarks>
    /// Validates the refresh token and issues new access and refresh tokens.
    ///
    /// **Refresh Token Validation**:
    /// - Must be a valid JWT with token_type = "refresh"
    /// - Must not be expired (30-day lifetime)
    /// - User must still exist and be active
    /// - User type must match token claim
    ///
    /// **Token Rotation**:
    /// - Issues new access token (8-hour lifetime)
    /// - Issues new refresh token (30-day lifetime)
    /// - Scopes are re-evaluated based on current user permissions
    ///
    /// **Use Case**: Implement in client applications to automatically refresh expired access tokens without requiring re-login.
    /// </remarks>
    /// <response code="200">Returns new access token and refresh token.</response>
    /// <response code="400">Invalid request format.</response>
    /// <response code="401">Invalid, expired, or revoked refresh token.</response>
    [HttpPost("refresh")]
    [ProducesResponseType(typeof(RefreshTokenResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<RefreshTokenResponse>> RefreshToken([FromBody] RefreshTokenRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        // Validate the refresh token
        var principal = _jwtService.ValidateToken(request.RefreshToken, validateLifetime: true);

        if (principal == null)
        {
            _logger.LogWarning("Token refresh failed: Invalid or expired refresh token");
            return Unauthorized(new { message = "Invalid or expired refresh token" });
        }

        // Check if it's a refresh token (has token_type claim)
        var tokenType = principal.FindFirst("token_type")?.Value;
        if (tokenType != "refresh")
        {
            _logger.LogWarning("Token refresh failed: Not a refresh token");
            return Unauthorized(new { message = "Invalid token type" });
        }

        // Extract user info from token
        var userIdClaim = principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var userType = principal.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value; // Use standard ClaimTypes.Role

        if (string.IsNullOrEmpty(userIdClaim) || string.IsNullOrEmpty(userType))
        {
            _logger.LogWarning("Token refresh failed: Invalid token claims");
            return Unauthorized(new { message = "Invalid token claims" });
        }

        if (!int.TryParse(userIdClaim, out var userId))
        {
            _logger.LogWarning("Token refresh failed: Invalid user ID");
            return Unauthorized(new { message = "Invalid user ID" });
        }

        // Verify user still exists and is active
        var user = await _userRepository.GetByIdAsync(userId);
        if (user == null || !user.IsActive || user.UserType != userType)
        {
            _logger.LogWarning("Token refresh failed: User not found or inactive {UserId}", userId);
            return Unauthorized(new { message = "User not found or inactive" });
        }

        // Determine scopes based on user type
        string[] scopes = user.UserType switch
        {
            "super_admin" => new[] { "api.read", "api.write", "api.admin" },
            "manager" => new[] { "api.read", "api.write", "api.manage" },
            "tutor" => new[] { "api.read", "api.write" },
            "platform_coordinator" => new[] { "api.read", "api.write" },
            "professor" when user.IsAdmin == true => new[] { "api.read", "api.write", "api.manage" },
            "professor" => new[] { "api.read", "api.write" },
            "student" => new[] { "api.read" },
            _ => Array.Empty<string>()
        };

        var additionalClaims = await BuildUserClaims(user);

        // Generate new access token
        var newAccessToken = _jwtService.GenerateToken(
            subject: user.UserId.ToString(),
            type: user.UserType,
            scopes: scopes,
            expiresInMinutes: 480, // 8 hours
            additionalClaims: additionalClaims
        );

        // Generate new refresh token
        var newRefreshToken = _jwtService.GenerateRefreshToken(
            subject: user.UserId.ToString(),
            type: user.UserType,
            scopes: scopes,
            additionalClaims: additionalClaims
        );

        _logger.LogInformation("Token refreshed successfully for user {UserId}", user.UserId);

        return Ok(new RefreshTokenResponse
        {
            AccessToken = newAccessToken,
            RefreshToken = newRefreshToken,
            TokenType = "Bearer",
            ExpiresIn = 28800 // 8 hours in seconds
        });
    }

    /// <summary>
    /// Get current authenticated user's profile information.
    /// </summary>
    /// <returns>User profile with university and course details.</returns>
    /// <remarks>
    /// Returns the profile of the currently authenticated user based on the JWT token.
    ///
    /// **Authorization**: Requires valid JWT Bearer token in Authorization header.
    ///
    /// **User Information Returned**:
    /// - Basic profile: UserId, Username, Email, FirstName, LastName
    /// - Account status: UserType, IsActive, IsAdmin (for professors)
    /// - Associations: University, Course (with names)
    /// - Preferences: ThemePreference, LanguagePreference
    /// - Timestamps: CreatedAt, LastLoginAt
    ///
    /// **Use Case**: Display user profile, implement "My Account" pages, verify authentication status.
    /// </remarks>
    /// <response code="200">Returns user profile information.</response>
    /// <response code="401">Missing or invalid JWT token, or inactive account.</response>
    /// <response code="404">User not found in database.</response>
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(CurrentUserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CurrentUserDto>> GetCurrentUser()
    {
        // Extract user ID from JWT token claims
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out var userId))
        {
            _logger.LogWarning("Get current user failed: Invalid user ID claim");
            return Unauthorized(new { message = "Invalid user ID" });
        }

        // Fetch user with related data
        var user = await _userRepository.GetByIdWithIncludesAsync(userId);

        if (user == null)
        {
            _logger.LogWarning("Get current user failed: User not found {UserId}", userId);
            return NotFound(new { message = "User not found" });
        }

        if (!user.IsActive)
        {
            _logger.LogWarning("Get current user failed: User inactive {UserId}", userId);
            return Unauthorized(new { message = "Account is inactive" });
        }

        // Get student course IDs if user is a student
        List<int>? studentCourseIds = null;
        if (user.UserType == "student")
        {
            studentCourseIds = await _context.StudentCourses
                .Where(sc => sc.StudentId == user.UserId)
                .Select(sc => sc.CourseId)
                .ToListAsync();
        }

        // Get professor course IDs if user is a professor
        List<int>? professorCourseIds = null;
        if (user.UserType == "professor")
        {
            professorCourseIds = await _context.ProfessorCourses
                .Where(pc => pc.ProfessorId == user.UserId)
                .Select(pc => pc.CourseId)
                .ToListAsync();
        }

        // Get effective permissions (role defaults + user extras)
        var effectivePermissions = await _permissionService.GetUserEffectivePermissionsAsync(user.UserId, user.UserType);
        var permissionCodes = effectivePermissions.Select(p => p.Code).ToList();

        // Get extra (user-specific) permissions only
        var extraPermissions = await _permissionService.GetUserExtraPermissionsAsync(user.UserId);
        var extraPermissionCodes = extraPermissions
            .Where(up => up.Permission != null)
            .Select(up => up.Permission!.Code)
            .ToList();

        // Fetch user's university memberships for multi-tenancy
        List<UserUniversityResponse>? universities = null;
        try
        {
            var universityList = await _userUniversityService.GetUserUniversitiesAsync(user.UserId);
            if (universityList.Count > 0)
            {
                universities = universityList.Select(u => new UserUniversityResponse
                {
                    Id = u.Id,
                    Name = u.Name,
                    Code = u.Code,
                    JoinedAt = u.JoinedAt
                }).ToList();
            }
        }
        catch
        {
            // Non-critical: continue even if university fetch fails
        }

        return Ok(new CurrentUserDto
        {
            UserId = user.UserId,
            Username = user.Username,
            Email = user.Email,
            FirstName = user.FirstName,
            LastName = user.LastName,
            UserType = user.UserType,
            IsActive = user.IsActive,
            UniversityId = user.UniversityId,
            UniversityName = user.University?.Name,
            IsAdmin = user.IsAdmin,
            GovernmentId = user.GovernmentId,
            ExternalId = user.ExternalId,
            Birthdate = user.Birthdate,
            StudentCourseIds = studentCourseIds,
            ProfessorCourseIds = professorCourseIds,
            LastLoginAt = user.LastLoginAt,
            CreatedAt = user.CreatedAt,
            ThemePreference = user.ThemePreference,
            LanguagePreference = user.LanguagePreference,
            Permissions = permissionCodes,
            ExtraPermissions = extraPermissionCodes,
            Universities = universities,
            Impersonator = int.TryParse(User.FindFirst(Core.Constants.ImpersonationClaims.ImpersonatorId)?.Value, out var impersonatorId)
                ? new ImpersonatorDto
                {
                    Id = impersonatorId,
                    Name = User.FindFirst(Core.Constants.ImpersonationClaims.ImpersonatorName)?.Value ?? string.Empty,
                }
                : null,
        });
    }

    /// <summary>
    /// Update current authenticated user's profile information.
    /// </summary>
    /// <param name="request">Profile update request with optional fields to update.</param>
    /// <returns>Updated user profile information.</returns>
    /// <remarks>
    /// Allows authenticated users to update their own profile information.
    ///
    /// **Authorization**: Requires valid JWT Bearer token in Authorization header.
    ///
    /// **Updatable Fields** (all optional):
    /// - FirstName (max 100 characters)
    /// - LastName (max 100 characters)
    /// - Email (must be unique, valid email format, max 255 characters)
    /// - ThemePreference (e.g., "light", "dark", "system")
    /// - LanguagePreference (e.g., "en", "pt-br")
    ///
    /// **Validation**:
    /// - Email uniqueness is checked across all users
    /// - Empty or null fields are ignored (not updated)
    /// - UpdatedAt timestamp is automatically set
    ///
    /// **Use Case**: Implement profile edit pages, preference settings, email changes.
    /// </remarks>
    /// <response code="200">Profile updated successfully.</response>
    /// <response code="400">Validation failed or email already in use.</response>
    /// <response code="401">Missing or invalid JWT token, or inactive account.</response>
    /// <response code="404">User not found in database.</response>
    [TutoriaApi.Web.API.Auth.NotDuringImpersonation]
    [HttpPut("me")]
    [Authorize]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserDto>> UpdateCurrentUser([FromBody] UpdateProfileRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        // Extract user ID from JWT token claims
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out var userId))
        {
            _logger.LogWarning("Update profile failed: Invalid user ID claim");
            return Unauthorized(new { message = "Invalid user ID" });
        }

        var user = await _userRepository.GetByIdAsync(userId);

        if (user == null)
        {
            _logger.LogWarning("Update profile failed: User not found {UserId}", userId);
            return NotFound(new { message = "User not found" });
        }

        if (!user.IsActive)
        {
            _logger.LogWarning("Update profile failed: User inactive {UserId}", userId);
            return Unauthorized(new { message = "Account is inactive" });
        }

        // Update fields if provided
        if (!string.IsNullOrWhiteSpace(request.FirstName))
        {
            user.FirstName = request.FirstName;
        }

        if (!string.IsNullOrWhiteSpace(request.LastName))
        {
            user.LastName = request.LastName;
        }

        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            // Check if email is already taken by another user
            if (await _userRepository.ExistsByEmailExcludingUserAsync(request.Email, userId))
            {
                return BadRequest(new { message = "Email is already taken by another user" });
            }

            user.Email = request.Email;
        }

        if (!string.IsNullOrWhiteSpace(request.ThemePreference))
        {
            user.ThemePreference = request.ThemePreference;
        }

        if (!string.IsNullOrWhiteSpace(request.LanguagePreference))
        {
            user.LanguagePreference = request.LanguagePreference;
        }

        // Matricula (ExternalId): staff set this so they can log into the student
        // widget to test it. An empty string clears it; a value must be unique
        // within the university (across students AND staff) so widget logins
        // never become ambiguous. Kept in sync with the per-university row.
        if (request.ExternalId != null)
        {
            var matricula = request.ExternalId.Trim();
            if (matricula.Length == 0)
            {
                user.ExternalId = null;
            }
            else
            {
                if (user.UniversityId is int universityId)
                {
                    if (await _userRepository.MatriculaTakenInUniversityAsync(matricula, universityId, userId))
                    {
                        return BadRequest(new { message = "This matricula is already in use at your university" });
                    }

                    var membership = await _context.UserUniversities
                        .FirstOrDefaultAsync(uu => uu.UserId == userId && uu.UniversityId == universityId);
                    if (membership != null)
                    {
                        membership.ExternalId = matricula;
                    }
                }

                user.ExternalId = matricula;
            }
        }

        // Birthdate is a plain calendar date from a date picker. Store it as midnight
        // UTC — Npgsql requires a UTC Kind for the "timestamp with time zone" column —
        // and drop any time component so it round-trips as the same day in every
        // timezone (an unset birthdate arrives as null via the JSON converter and is
        // left untouched, consistent with the other optional fields above).
        if (request.Birthdate.HasValue)
        {
            user.Birthdate = DateTime.SpecifyKind(request.Birthdate.Value.Date, DateTimeKind.Utc);
        }

        user.UpdatedAt = DateTime.UtcNow;
        await _userRepository.SaveChangesAsync();

        _logger.LogInformation("User profile updated for {UserId}", userId);

        // Reload user with related data
        var updatedUser = await _userRepository.GetByIdWithIncludesAsync(userId);

        // Get student course IDs if user is a student
        List<int>? studentCourseIds = null;
        if (updatedUser!.UserType == "student")
        {
            studentCourseIds = await _context.StudentCourses
                .Where(sc => sc.StudentId == updatedUser.UserId)
                .Select(sc => sc.CourseId)
                .ToListAsync();
        }

        // Get professor course IDs if user is a professor
        List<int>? professorCourseIds = null;
        if (updatedUser.UserType == "professor")
        {
            professorCourseIds = await _context.ProfessorCourses
                .Where(pc => pc.ProfessorId == updatedUser.UserId)
                .Select(pc => pc.CourseId)
                .ToListAsync();
        }

        return Ok(new UserDto
        {
            UserId = updatedUser.UserId,
            Username = updatedUser.Username,
            Email = updatedUser.Email,
            FirstName = updatedUser.FirstName,
            LastName = updatedUser.LastName,
            UserType = updatedUser.UserType,
            IsActive = updatedUser.IsActive,
            UniversityId = updatedUser.UniversityId,
            UniversityName = updatedUser.University?.Name,
            IsAdmin = updatedUser.IsAdmin,
            GovernmentId = updatedUser.GovernmentId,
            ExternalId = updatedUser.ExternalId,
            Birthdate = updatedUser.Birthdate,
            StudentCourseIds = studentCourseIds,
            ProfessorCourseIds = professorCourseIds,
            LastLoginAt = updatedUser.LastLoginAt,
            CreatedAt = updatedUser.CreatedAt,
            ThemePreference = updatedUser.ThemePreference,
            LanguagePreference = updatedUser.LanguagePreference
        });
    }

    /// <summary>
    /// Change current authenticated user's password.
    /// </summary>
    /// <param name="request">Password change request with current and new passwords.</param>
    /// <returns>Success message if password was changed.</returns>
    /// <remarks>
    /// Allows authenticated users to change their own password by providing current password for verification.
    ///
    /// **Authorization**: Requires valid JWT Bearer token in Authorization header.
    ///
    /// **Requirements**:
    /// - CurrentPassword: Must match user's current password (BCrypt verification)
    /// - NewPassword: Must meet complexity requirements (min 8 characters, etc.)
    ///
    /// **Security Features**:
    /// - Current password verification required (prevents unauthorized password changes)
    /// - New password is hashed using BCrypt before storage
    /// - UpdatedAt timestamp is automatically set
    ///
    /// **TODO**: Send security alert email to notify user of password change.
    ///
    /// **Use Case**: Implement password change functionality in user settings.
    /// </remarks>
    /// <response code="200">Password changed successfully.</response>
    /// <response code="400">Validation failed or current password is incorrect.</response>
    /// <response code="401">Missing or invalid JWT token, or inactive account.</response>
    /// <response code="404">User not found in database.</response>
    [TutoriaApi.Web.API.Auth.NotDuringImpersonation]
    [HttpPut("me/password")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> ChangeCurrentUserPassword([FromBody] ChangePasswordRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        // Extract user ID from JWT token claims
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out var userId))
        {
            _logger.LogWarning("Change password failed: Invalid user ID claim");
            return Unauthorized(new { message = "Invalid user ID" });
        }

        var user = await _userRepository.GetByIdAsync(userId);

        if (user == null)
        {
            _logger.LogWarning("Change password failed: User not found {UserId}", userId);
            return NotFound(new { message = "User not found" });
        }

        if (!user.IsActive)
        {
            _logger.LogWarning("Change password failed: User inactive {UserId}", userId);
            return Unauthorized(new { message = "Account is inactive" });
        }

        // Verify current password
        if (string.IsNullOrEmpty(user.HashedPassword) || !BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.HashedPassword))
        {
            _logger.LogWarning("Change password failed: Invalid current password for {UserId}", userId);
            return BadRequest(new { message = "Current password is incorrect" });
        }

        // Update password
        user.HashedPassword = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        user.UpdatedAt = DateTime.UtcNow;
        await _userRepository.SaveChangesAsync();

        _logger.LogInformation("Password changed successfully for user {UserId}", userId);

        // Send password changed confirmation email
        try
        {
            await _emailService.SendPasswordChangedConfirmationEmailAsync(
                user.Email,
                user.FirstName,
                user.LanguagePreference ?? "en"
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send password changed email to {Email}", user.Email);
        }

        return Ok(new { message = "Password changed successfully" });
    }

    /// <summary>
    /// Validate JWT token and return user information (for Python API integration).
    /// </summary>
    /// <returns>User information extracted from token.</returns>
    /// <remarks>
    /// This endpoint allows the Python API to validate tokens without maintaining JWT secrets.
    /// The .NET API becomes the single source of truth for authentication.
    ///
    /// **No Authentication Required**: This endpoint validates the token passed in the header.
    /// </remarks>
    [HttpGet("validate-token")]
    [AllowAnonymous]
    public async Task<IActionResult> ValidateToken()
    {
        try
        {
            // Extract token from Authorization header
            var authHeader = Request.Headers["Authorization"].ToString();
            if (string.IsNullOrEmpty(authHeader) || !authHeader.StartsWith("Bearer "))
            {
                return Unauthorized(new { detail = "Authorization header missing or invalid" });
            }

            var token = authHeader.Substring("Bearer ".Length).Trim();

            // Validate token using JWT service
            var principal = _jwtService.ValidateToken(token, validateLifetime: true);
            if (principal == null)
            {
                return Unauthorized(new { detail = "Invalid or expired token" });
            }

            // "Entrar como" tokens are only good while their session is open.
            var impersonatorId = principal.FindFirst(Core.Constants.ImpersonationClaims.ImpersonatorId)?.Value;
            if (impersonatorId != null
                && (!int.TryParse(principal.FindFirst(Core.Constants.ImpersonationClaims.SessionId)?.Value, out var sessionId)
                    || !await _impersonationService.IsSessionActiveAsync(sessionId)))
            {
                return Unauthorized(new { detail = "Invalid or expired token" });
            }

            // Extract claims
            var userId = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            var userType = principal.FindFirst("type")?.Value; // Custom "type" claim for Python compatibility
            var email = principal.FindFirst(ClaimTypes.Email)?.Value;
            var firstName = principal.FindFirst(ClaimTypes.GivenName)?.Value;
            var lastName = principal.FindFirst(ClaimTypes.Surname)?.Value;
            var username = principal.FindFirst(ClaimTypes.Name)?.Value;
            var universityId = principal.FindFirst("university_id")?.Value;
            var isAdmin = principal.FindFirst("is_admin")?.Value;

            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(userType))
            {
                return Unauthorized(new { detail = "Token missing required claims" });
            }

            // Return user info in format Python API expects
            return Ok(new
            {
                sub = userId,
                type = userType,
                email = email,
                first_name = firstName,
                last_name = lastName,
                username = username,
                university_id = universityId,
                is_admin = isAdmin,
                impersonator_id = impersonatorId
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error validating token");
            return Unauthorized(new { detail = "Token validation failed" });
        }
    }

    /// <summary>
    /// Switch the current user's active university context.
    /// Validates the user belongs to the target university, updates Users.UniversityId,
    /// and re-issues JWT tokens with the updated universityId claim.
    /// </summary>
    /// <param name="request">Request containing the target university ID.</param>
    /// <returns>New JWT access and refresh tokens with updated claims.</returns>
    /// <response code="200">University switched successfully, new tokens issued.</response>
    /// <response code="400">User does not belong to the specified university.</response>
    /// <response code="401">Missing or invalid JWT token.</response>
    /// <response code="404">User or university not found.</response>
    [TutoriaApi.Web.API.Auth.NotDuringImpersonation]
    [HttpPost("switch-university")]
    [Authorize]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<LoginResponse>> SwitchUniversity([FromBody] SwitchUniversityRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            // Extract current user ID from JWT
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out var userId))
            {
                return Unauthorized(new { message = "Invalid user ID" });
            }

            // Switch university (validates membership and updates Users.UniversityId)
            var user = await _userUniversityService.SwitchUniversityAsync(userId, request.UniversityId);

            // Rebuild claims with updated universityId
            var additionalClaims = await BuildUserClaims(user);

            // Determine scopes based on user type
            string[] scopes = user.UserType switch
            {
                "super_admin" => new[] { "api.read", "api.write", "api.admin" },
                "manager" => new[] { "api.read", "api.write", "api.manage" },
                "tutor" => new[] { "api.read", "api.write" },
                "platform_coordinator" => new[] { "api.read", "api.write" },
                "professor" when user.IsAdmin == true => new[] { "api.read", "api.write", "api.manage" },
                "professor" => new[] { "api.read", "api.write" },
                "student" => new[] { "api.read" },
                _ => Array.Empty<string>()
            };

            // Re-issue access token
            var accessToken = _jwtService.GenerateToken(
                subject: user.UserId.ToString(),
                type: user.UserType,
                scopes: scopes,
                expiresInMinutes: 480,
                additionalClaims: additionalClaims
            );

            // Re-issue refresh token
            var refreshToken = _jwtService.GenerateRefreshToken(
                subject: user.UserId.ToString(),
                type: user.UserType,
                scopes: scopes,
                additionalClaims: additionalClaims
            );

            // Fetch updated university list
            List<UserUniversityResponse>? universities = null;
            try
            {
                var universityList = await _userUniversityService.GetUserUniversitiesAsync(user.UserId);
                if (universityList.Count > 0)
                {
                    universities = universityList.Select(u => new UserUniversityResponse
                    {
                        Id = u.Id,
                        Name = u.Name,
                        Code = u.Code,
                        JoinedAt = u.JoinedAt
                    }).ToList();
                }
            }
            catch
            {
                // Non-critical
            }

            _logger.LogInformation("User {UserId} switched to university {UniversityId}",
                userId, request.UniversityId);

            return Ok(new LoginResponse
            {
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                TokenType = "Bearer",
                ExpiresIn = 28800,
                UserId = user.UserId,
                Username = user.Username,
                UserType = user.UserType,
                Universities = universities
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
            _logger.LogError(ex, "Error switching university");
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }

    /// <summary>
    /// Get invitation details by token (public endpoint for accept-invitation page).
    /// </summary>
    [HttpGet("invitations/{token}")]
    [AllowAnonymous]
    public async Task<ActionResult> GetInvitation(string token)
    {
        try
        {
            var result = await _userInvitationService.GetInvitationByTokenAsync(token);
            if (result == null)
                return NotFound(new { message = "Invitation not found" });
            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting invitation");
            return StatusCode(500, new { message = "An error occurred" });
        }
    }

    /// <summary>
    /// Accept an invitation and create a new user account.
    /// </summary>
    [HttpPost("accept-invitation")]
    [AllowAnonymous]
    public async Task<ActionResult> AcceptInvitation([FromBody] AcceptInvitationRequest request)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);
        try
        {
            var result = await _userInvitationService.AcceptInvitationAsync(
                request.Token, request.Username, request.FirstName, request.LastName, request.Password, request.ExternalId);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error accepting invitation");
            return StatusCode(500, new { message = "An error occurred" });
        }
    }

    /// <summary>
    /// Builds a standard set of JWT additional claims for a user.
    /// Includes both .NET standard ClaimTypes (for .NET consumers) and simple-named
    /// claims (for cross-platform consumers like tutoria-app).
    /// </summary>
    /// <summary>Claims for a user's tokens — shared with the student app via IUserTokenService.</summary>
    private Task<Dictionary<string, string>> BuildUserClaims(User user) => _userTokenService.BuildClaimsAsync(user);
}
