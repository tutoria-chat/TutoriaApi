# Tutoria Management & Auth API - Development Guidelines

## Technology Stack
- **Framework**: .NET 10
- **Database**: PostgreSQL
- **ORM**: Entity Framework Core with EF Migrations
- **Migrations**: Run `dotnet ef migrations add <Name> --project src/TutoriaApi.Infrastructure --startup-project src/TutoriaApi.Web.API` to create; migrations auto-apply on startup

## Architecture

### Onion Architecture (DDD)
```
TutoriaApi/
├── src/
│   ├── TutoriaApi.Web.Management/    # Management endpoints
│   ├── TutoriaApi.Web.Auth/          # Authentication endpoints
│   ├── TutoriaApi.Infrastructure/    # EF Core, Repositories, External services
│   └── TutoriaApi.Core/              # Domain entities, Interfaces, Business logic
```

### Design Patterns
- **Service Pattern**: Business logic in services (NOT CQRS/MediatR)
- **Repository Pattern**: Data access abstraction for database operations
- **Dependency Injection**: Standard .NET DI container with automatic registration (see below)

### Separation of Concerns - CRITICAL RULES

**Controllers (Lean & Simple)**:
- Validate request DTOs (ModelState, manual validation)
- Call service methods **ALWAYS wrapped in try-catch blocks**
- Handle authorization checks (via attributes or manual checks)
- Map service results to HTTP responses (Ok, BadRequest, NotFound, etc.)
- **NO business logic**
- **NO database queries**
- **NO direct repository calls** (use services instead)

**CRITICAL: Exception Handling in Controllers**
- **EVERY service call MUST be wrapped in try-catch**
- Handle expected exceptions (KeyNotFoundException, InvalidOperationException, etc.)
- Log unexpected exceptions with full details
- Return appropriate HTTP status codes (404, 400, 500)
- NEVER let exceptions bubble up to the client unhandled

**Services (Business Logic)**:
- Contain all business logic and orchestration
- Validate business rules (not just data annotations)
- Orchestrate multiple repository calls if needed
- Transform data between domain entities and DTOs
- Handle complex operations (aggregations, calculations, transformations)
- **NO direct DbContext access** (use repositories)
- **NO HTTP concerns** (no StatusCode, no ActionResult)

**Repositories (Data Access Only)**:
- Execute database queries using DbContext
- Implement CRUD operations
- Provide specialized query methods (filters, includes, counts)
- Return domain entities or primitive types (int, bool)
- **NO business logic**
- **NO DTOs** (work with entities only)

**Example - GOOD Architecture**:
```csharp
// Repository - Data access only
public class UniversityRepository : IUniversityRepository
{
    private readonly TutoriaDbContext _context;

    public async Task<int> GetProfessorsCountAsync(int universityId)
    {
        return await _context.Users
            .Where(u => u.UserType == "professor" && u.UniversityId == universityId)
            .CountAsync();
    }
}

// Service - Business logic
public class UniversityService : IUniversityService
{
    private readonly IUniversityRepository _repository;

    public async Task<UniversityDetailDto> GetUniversityDetailAsync(int id)
    {
        var university = await _repository.GetByIdWithCoursesAsync(id);
        if (university == null) return null;

        var professorsCount = await _repository.GetProfessorsCountAsync(id);

        // Business logic: build DTO with aggregated data
        return new UniversityDetailDto
        {
            Id = university.Id,
            Name = university.Name,
            ProfessorsCount = professorsCount,
            // ... more mapping
        };
    }
}

// Controller - Lean & simple with proper error handling
public class UniversitiesController : ControllerBase
{
    private readonly IUniversityService _service;
    private readonly ILogger<UniversitiesController> _logger;

    [HttpGet("{id}")]
    public async Task<ActionResult<UniversityDetailDto>> GetUniversity(int id)
    {
        try
        {
            var result = await _service.GetUniversityDetailAsync(id);

            if (result == null)
                return NotFound(new { message = "University not found" });

            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting university with ID {Id}", id);
            return StatusCode(500, new { message = "An error occurred while processing your request" });
        }
    }
}
```

**Example - BAD Architecture** (DO NOT DO THIS):
```csharp
// ❌ BAD: Service accessing DbContext directly
public class UniversityService
{
    private readonly TutoriaDbContext _context; // ❌ NO!

    public async Task<int> GetProfessorsCountAsync(int universityId)
    {
        return await _context.Users.CountAsync(); // ❌ Should be in repository!
    }
}

// ❌ BAD: Controller with business logic
[HttpGet("{id}")]
public async Task<ActionResult> GetUniversity(int id)
{
    var university = await _repository.GetByIdAsync(id); // ❌ Should call service!

    // ❌ Business logic in controller!
    var professorsCount = await _context.Users
        .Where(u => u.UniversityId == id)
        .CountAsync();

    // ❌ Complex mapping in controller!
    var dto = new UniversityDto { ... };
    return Ok(dto);
}
```

## Unit Testing Requirements

### MANDATORY: All New Features Must Have Unit Tests
**CRITICAL**: Starting immediately, **ALL new features, endpoints, services, and repositories MUST include comprehensive unit tests**.

**Test Coverage Requirements:**
- ✅ **Repository Tests**: Mock EF Core DbContext and DbSet operations
- ✅ **Service Tests**: Mock repository dependencies
- ✅ **Controller Tests**: Mock service dependencies
- ✅ Test all success paths and error scenarios
- ✅ Test authorization and access control logic
- ✅ Test exception handling

**Test Project Location:**
- `TutoriaApi/tests/TutoriaApi.Tests.Unit/`

**Testing Framework:**
- **XUnit**: Test framework
- **Moq**: Mocking library
- **Naming**: `*Tests.cs` suffix for test files

### Repository Unit Tests

**Purpose:** Test data access logic without hitting the database.

**Key Points:**
- Mock `DbContext` and `DbSet<T>` using Moq
- Test LINQ queries and filtering logic
- Test includes (eager loading)
- Verify correct EF Core method calls

**Example:**
```csharp
public class UniversityRepositoryTests
{
    private readonly Mock<TutoriaDbContext> _contextMock;
    private readonly Mock<DbSet<University>> _dbSetMock;
    private readonly UniversityRepository _repository;

    public UniversityRepositoryTests()
    {
        _contextMock = new Mock<TutoriaDbContext>();
        _dbSetMock = new Mock<DbSet<University>>();

        _contextMock.Setup(c => c.Universities).Returns(_dbSetMock.Object);
        _repository = new UniversityRepository(_contextMock.Object);
    }

    [Fact]
    public async Task GetByIdAsync_ExistingId_ReturnsUniversity()
    {
        // Arrange
        var universityId = 1;
        var university = new University { Id = universityId, Name = "Test University" };

        _dbSetMock.Setup(d => d.FindAsync(universityId))
            .ReturnsAsync(university);

        // Act
        var result = await _repository.GetByIdAsync(universityId);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(universityId, result.Id);
        Assert.Equal("Test University", result.Name);
    }

    [Fact]
    public async Task GetByIdAsync_NonExistentId_ReturnsNull()
    {
        // Arrange
        var universityId = 999;
        _dbSetMock.Setup(d => d.FindAsync(universityId))
            .ReturnsAsync((University?)null);

        // Act
        var result = await _repository.GetByIdAsync(universityId);

        // Assert
        Assert.Null(result);
    }
}
```

### Service Unit Tests

**Purpose:** Test business logic without database dependencies.

**Key Points:**
- Mock repository interfaces
- Test business rules and validations
- Test authorization logic
- Test exception scenarios
- Mock external HTTP calls (IHttpClientFactory)

**Example:**
```csharp
public class UniversityServiceTests
{
    private readonly Mock<IUniversityRepository> _repositoryMock;
    private readonly Mock<ILogger<UniversityService>> _loggerMock;
    private readonly UniversityService _service;

    public UniversityServiceTests()
    {
        _repositoryMock = new Mock<IUniversityRepository>();
        _loggerMock = new Mock<ILogger<UniversityService>>();
        _service = new UniversityService(_repositoryMock.Object, _loggerMock.Object);
    }

    [Fact]
    public async Task GetUniversityDetailAsync_ExistingUniversity_ReturnsDto()
    {
        // Arrange
        var universityId = 1;
        var university = new University
        {
            Id = universityId,
            Name = "Test University",
            Code = "TEST"
        };

        _repositoryMock.Setup(r => r.GetByIdWithCoursesAsync(universityId))
            .ReturnsAsync(university);
        _repositoryMock.Setup(r => r.GetProfessorsCountAsync(universityId))
            .ReturnsAsync(5);

        // Act
        var result = await _service.GetUniversityDetailAsync(universityId);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(universityId, result.Id);
        Assert.Equal("Test University", result.Name);
        Assert.Equal(5, result.ProfessorsCount);
    }

    [Fact]
    public async Task GetUniversityDetailAsync_NonExistentUniversity_ReturnsNull()
    {
        // Arrange
        var universityId = 999;
        _repositoryMock.Setup(r => r.GetByIdWithCoursesAsync(universityId))
            .ReturnsAsync((University?)null);

        // Act
        var result = await _service.GetUniversityDetailAsync(universityId);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task CreateUniversityAsync_UnauthorizedUser_ThrowsUnauthorizedAccessException()
    {
        // Arrange
        var university = new University { Name = "New University" };
        var user = new User { UserId = 1, UserType = "professor" }; // Not super_admin

        // Act & Assert
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.CreateUniversityAsync(university, user));
    }
}
```

### Controller Unit Tests

**Purpose:** Test HTTP endpoint behavior and response mapping.

**Key Points:**
- Mock service interfaces
- Test HTTP status codes (200, 400, 404, 500, etc.)
- Test DTO mapping
- Test exception handling
- Test authorization (via claims or attributes)
- Setup `ControllerContext` with claims for authentication tests

**Example:**
```csharp
public class UniversitiesControllerTests
{
    private readonly Mock<IUniversityService> _serviceMock;
    private readonly Mock<ILogger<UniversitiesController>> _loggerMock;
    private readonly UniversitiesController _controller;

    public UniversitiesControllerTests()
    {
        _serviceMock = new Mock<IUniversityService>();
        _loggerMock = new Mock<ILogger<UniversitiesController>>();
        _controller = new UniversitiesController(_serviceMock.Object, _loggerMock.Object);

        // Setup authentication context
        SetupControllerContext();
    }

    [Fact]
    public async Task GetUniversity_ExistingId_ReturnsOkWithDto()
    {
        // Arrange
        var universityId = 1;
        var dto = new UniversityDetailDto
        {
            Id = universityId,
            Name = "Test University"
        };

        _serviceMock.Setup(s => s.GetUniversityDetailAsync(universityId))
            .ReturnsAsync(dto);

        // Act
        var result = await _controller.GetUniversity(universityId);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        var returnedDto = Assert.IsType<UniversityDetailDto>(okResult.Value);
        Assert.Equal(universityId, returnedDto.Id);
    }

    [Fact]
    public async Task GetUniversity_NonExistentId_ReturnsNotFound()
    {
        // Arrange
        var universityId = 999;
        _serviceMock.Setup(s => s.GetUniversityDetailAsync(universityId))
            .ReturnsAsync((UniversityDetailDto?)null);

        // Act
        var result = await _controller.GetUniversity(universityId);

        // Assert
        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [Fact]
    public async Task GetUniversity_ServiceThrowsException_Returns500()
    {
        // Arrange
        var universityId = 1;
        _serviceMock.Setup(s => s.GetUniversityDetailAsync(universityId))
            .ThrowsAsync(new Exception("Database error"));

        // Act
        var result = await _controller.GetUniversity(universityId);

        // Assert
        var objectResult = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(500, objectResult.StatusCode);
    }

    private void SetupControllerContext()
    {
        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, "1"),
            new Claim(ClaimTypes.Name, "testuser"),
            new Claim(ClaimTypes.Email, "test@example.com"),
            new Claim(ClaimTypes.Role, "super_admin")
        };

        var identity = new ClaimsIdentity(claims, "TestAuthType");
        var claimsPrincipal = new ClaimsPrincipal(identity);

        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = claimsPrincipal }
        };
    }
}
```

### Mocking EF Core DbContext and DbSet

**Important Notes:**
- Use `Mock<DbSet<T>>` for queryable collections
- Use `SetupSequence` when repository methods are called multiple times with different results
- Use `Returns(Task.CompletedTask)` for void async methods (like `UpdateAsync`)
- Use `ReturnsAsync` for methods returning `Task<T>`

**Common Patterns:**

```csharp
// Mock UpdateAsync (returns Task, not Task<T>)
_repositoryMock.Setup(r => r.UpdateAsync(It.IsAny<University>()))
    .Returns(Task.CompletedTask);

// Mock sequence of calls (first call returns X, second returns Y)
_repositoryMock.SetupSequence(r => r.GetByIdAsync(fileId))
    .ReturnsAsync(fileWithStatusPending)    // First call
    .ReturnsAsync(fileWithStatusCompleted); // Second call

// Mock HttpClient for external API calls
var handlerMock = new Mock<HttpMessageHandler>();
handlerMock.Protected()
    .Setup<Task<HttpResponseMessage>>(
        "SendAsync",
        ItExpr.IsAny<HttpRequestMessage>(),
        ItExpr.IsAny<CancellationToken>())
    .ReturnsAsync(new HttpResponseMessage
    {
        StatusCode = HttpStatusCode.OK,
        Content = new StringContent("{\"status\":\"success\"}")
    });

var httpClient = new HttpClient(handlerMock.Object);
_httpClientFactoryMock.Setup(f => f.CreateClient(It.IsAny<string>()))
    .Returns(httpClient);
```

### Test Organization

**File Structure:**
```
TutoriaApi.Tests.Unit/
├── Controllers/
│   ├── UniversitiesControllerTests.cs
│   ├── CoursesControllerTests.cs
│   └── VideosControllerTests.cs
├── Services/
│   ├── UniversityServiceTests.cs
│   ├── CourseServiceTests.cs
│   └── VideoTranscriptionServiceTests.cs
└── Repositories/
    ├── UniversityRepositoryTests.cs
    ├── CourseRepositoryTests.cs
    └── FileRepositoryTests.cs
```

**Test Naming Convention:**
- Test class: `{ClassName}Tests`
- Test method: `{MethodName}_{Scenario}_{ExpectedResult}`
- Examples:
  - `GetByIdAsync_ExistingId_ReturnsEntity`
  - `CreateAsync_InvalidData_ThrowsValidationException`
  - `DeleteAsync_UnauthorizedUser_ThrowsForbidden`

### Running Tests

```bash
# Build tests
cd TutoriaApi/tests/TutoriaApi.Tests.Unit
dotnet build

# Run all tests
dotnet test

# Run with verbose output
dotnet test --verbosity normal

# Run with code coverage
dotnet test --collect:"XPlat Code Coverage"
```

### Test Quality Standards

**Required Test Scenarios:**
1. ✅ Happy path (success case)
2. ✅ Entity not found (null handling)
3. ✅ Unauthorized access (wrong user/role)
4. ✅ Invalid input (validation failures)
5. ✅ External service errors (HTTP failures, timeouts)
6. ✅ Unexpected exceptions

**Assertions:**
- Use specific assertions (`Assert.Equal`, `Assert.NotNull`, `Assert.True`)
- Avoid generic `Assert.True(result != null)` - use `Assert.NotNull(result)`
- Verify repository/service method calls with `Verify`
- Check exception messages contain expected text

**Anti-Patterns to Avoid:**
- ❌ Testing implementation details instead of behavior
- ❌ Testing framework code (EF Core, ASP.NET Core)
- ❌ Hitting real databases or external APIs
- ❌ Tests that depend on each other (must be independent)
- ❌ Hardcoding dates/times (use test constants or freeze time)

## Running the API

### IMPORTANT: DO NOT Run as Background Task
**NEVER run .NET APIs as background tasks** using `dotnet run` with `run_in_background: true`.

**Why:**
- The user manages the .NET API instances themselves
- Running in background causes file locking issues (DLL conflicts)
- Multiple instances can cause port conflicts
- User may already have Visual Studio or Rider running the API

**What to do instead:**
- If you need to test API changes, ask the user to restart their API instance
- For build verification, use `dotnet build` (NOT `dotnet run`)
- Only run `dotnet test` for unit tests if explicitly requested

## Configuration & Secrets Management

### appsettings.json Configuration Structure

**Local Development** (`appsettings.json` / `appsettings.Development.json`):
- Contains placeholder values and defaults
- Safe to commit to source control
- Example values like `"your-api-key-here"` or `"localhost:8000"`

**Production Configuration** (`appsettings.Production.json`):
- **NEVER committed to source control**
- Generated at deployment time by CI/CD pipeline
- Populated with secrets from GitHub Secrets

### Required Configuration Sections

```json
{
  "ConnectionStrings": {
    "TutoriaDb": "PostgreSQL connection string (Host=...;Database=...;Username=...;Password=...)"
  },
  "AiApi": {
    "BaseUrl": "http://localhost:8000"  // tutoria-api (Python AI service)
  },
  "Jwt": {
    "SecretKey": "Your secret key (min 32 chars)",
    "Issuer": "TutoriaAuthApi",
    "Audience": "TutoriaApi"
  },
  "AzureStorage": {
    "ConnectionString": "Azure Storage connection string",
    "ContainerName": "tutoria-files"
  },
  "OpenAI": {
    "ApiKey": "sk-proj-..."
  },
  "AWS": {
    "Region": "us-east-2",
    "AccessKeyId": "AWS access key",
    "SecretAccessKey": "AWS secret key"
  },
  "Resend": {
    "ApiKey": "your-resend-api-key-here"
  },
  "Email": {
    "FromAddress": "noreply@example.com",
    "FromName": "Tutoria",
    "FrontendUrl": "https://app.tutoria.com",
    "LogoUrl": "https://cdn.tutoria.com/logo.png",
    "Enabled": true
  }
}
```

### GitHub Secrets for CI/CD

**CRITICAL**: When adding new configuration values to `appsettings.json`, you **MUST** also add corresponding GitHub Secrets for both DEV and PROD environments.

**GitHub Secrets Naming Convention:**
- Development: `DEV_{SECTION}_{KEY}` (e.g., `DEV_AI_API_BASE_URL`)
- Production: `PROD_{SECTION}_{KEY}` (e.g., `PROD_AI_API_BASE_URL`)

**Current Required Secrets:**

**Development Secrets (DEV_*):**
- `DEV_DB_CONNECTION_STRING` - PostgreSQL connection string
- `DEV_AI_API_BASE_URL` - AI API (Python) base URL
- `DEV_JWT_SECRET_KEY` - JWT signing key
- `DEV_JWT_ISSUER` - JWT issuer
- `DEV_JWT_AUDIENCE` - JWT audience
- `DEV_AZURE_STORAGE_CONNECTION_STRING` - Azure Blob Storage
- `DEV_AZURE_STORAGE_CONTAINER` - Container name
- `DEV_OPENAI_API_KEY` - OpenAI API key
- `DEV_AWS_SES_REGION` - AWS SES region
- `DEV_AWS_SES_ACCESS_KEY_ID` - AWS SES access key
- `DEV_AWS_SES_SECRET_ACCESS_KEY` - AWS SES secret key
- `DEV_AWS_DYNAMODB_ENABLED` - Enable/disable DynamoDB analytics ("true" or "false")
- `DEV_AWS_DYNAMODB_CHAT_TABLE` - DynamoDB table name for chat messages (e.g., "ChatMessages")
- `DEV_RESEND_API_KEY` - Resend email service API key
- `DEV_EMAIL_FROM_ADDRESS` - Email sender address
- `DEV_EMAIL_FROM_NAME` - Email sender name
- `DEV_EMAIL_FRONTEND_URL` - Frontend URL for emails
- `DEV_EMAIL_LOGO_URL` - Logo URL for emails
- `DEV_AWS_ACCESS_KEY_ID` - AWS credentials for EB deployment
- `DEV_AWS_SECRET_ACCESS_KEY` - AWS secret for EB deployment
- `DEV_EB_S3_BUCKET` - Elastic Beanstalk S3 bucket

**Production Secrets (PROD_*):**
- Same as DEV secrets but with `PROD_` prefix

**How to Add a New Secret:**

1. **Add to `appsettings.json`** with placeholder value:
   ```json
   "NewService": {
     "ApiKey": "your-api-key-here"
   }
   ```

2. **Update CI/CD Pipeline** (`.github/workflows/pipeline.yml`):
   ```yaml
   # In both deploy-dev and deploy-prod jobs
   "NewService": {
     "ApiKey": "${{ secrets.DEV_NEW_SERVICE_API_KEY }}"
   }
   ```

3. **Add GitHub Secret** in repository settings:
   - Go to: Settings → Secrets and variables → Actions
   - Click "New repository secret"
   - Name: `DEV_NEW_SERVICE_API_KEY`
   - Value: The actual secret value
   - Repeat for `PROD_NEW_SERVICE_API_KEY`

4. **Document in CLAUDE.md**: Add the new secret to the list above

**Important Notes:**
- ⚠️ Secrets are injected at deployment time, not stored in Git
- ⚠️ Local development uses `appsettings.Development.json` (not Production)
- ⚠️ Never hardcode production values in source control
- ⚠️ Test deployments will fail if required secrets are missing

### Future: Migration to Secure Vaults

**TODO**: Migrate secrets from GitHub Secrets to centralized secret management:
- **Azure**: Azure Key Vault (AKV) + Azure App Configuration (AAC)
- **AWS**: AWS Secrets Manager + AWS Systems Manager Parameter Store

**Benefits:**
- ✅ Centralized secret rotation
- ✅ Audit logging for secret access
- ✅ Fine-grained access control
- ✅ Automatic secret versioning
- ✅ Integration with multiple services (not just CI/CD)

See `TODO.md` for migration plan.

## Code Standards

### Naming Conventions
- **C# Properties**: PascalCase (e.g., `FirstName`, `CourseId`, `IsActive`)
- **JSON Properties**: camelCase (e.g., `firstName`, `courseId`, `isActive`) - automatic via ASP.NET Core
- **API Endpoints**: `/api/[controller]` pattern with standard HTTP verbs
- **NO snake_case**: The old tutoria-api used snake_case, we are migrating away from that
- **NO API Versioning**: No `/v1/` or `/v2/` in routes - treating as a whole new life, clean slate
- **Slang**: "unies" = unit tests (XUnit)

### DTOs and Mapping
- **Always use DTOs** for API requests and responses (never expose entities directly)
- **AutoMapper**: Use if complex mappings are needed, otherwise manual mapping is fine
- **Validation**: Use Data Annotations on DTOs (`[Required]`, `[MaxLength]`, etc.)
- **Naming**: Request DTOs end with `Request`, Response DTOs end with `Response` or DTO suffix

### Namespace Pattern
Use the newer file-scoped namespace declaration:
```csharp
namespace TutoriaApi.Core.Entities;

public class University
{
    // class implementation
}
```

### Project Structure
- **Core**: Domain entities, domain services, repository interfaces, service interfaces
- **Infrastructure**: EF Core DbContext, repository implementations, external service integrations
- **Web Projects**: Controllers, DTOs, middleware, configuration

### Automatic Dependency Injection
**IMPORTANT**: This project uses **automatic DI registration** for repositories and services.

**How it works:**
- All repository interfaces (`I*Repository`) in `Core.Interfaces` are automatically registered
- All service interfaces (`I*Service`) in `Core.Interfaces` are automatically registered
- Implementations are auto-discovered from `Infrastructure.Repositories` and `Infrastructure.Services`
- Matching is done by interface name (e.g., `IAIModelRepository` → `AIModelRepository`)
- All registered as Scoped lifetime

**Benefits:**
- No manual registration needed in `Program.cs`
- Just create `IMyRepository` interface + `MyRepository` implementation and it's auto-wired
- Reduces boilerplate and ensures consistency
- Console logs show what was registered on startup

**Implementation:** See `TutoriaApi.Infrastructure/DependencyInjection.cs`

**Example:**
```csharp
// 1. Create interface in Core
public interface IAIModelRepository : IRepository<AIModel>
{
    Task<AIModel?> GetByModelNameAsync(string modelName);
}

// 2. Create implementation in Infrastructure
public class AIModelRepository : Repository<AIModel>, IAIModelRepository
{
    public async Task<AIModel?> GetByModelNameAsync(string modelName)
    {
        return await _dbSet.FirstOrDefaultAsync(a => a.ModelName == modelName);
    }
}

// 3. That's it! No Program.cs changes needed
// On startup you'll see:
// ✓ Registered: IAIModelRepository → AIModelRepository
```

**Adding new repositories:**
1. Create interface in `TutoriaApi.Core/Interfaces/I*Repository.cs`
2. Create implementation in `TutoriaApi.Infrastructure/Repositories/*Repository.cs`
3. Done! Auto-registered via reflection

## Migration Strategy

### Scope
This API handles:
- **Management endpoints**: Modules, Universities, Courses, etc.
- **Authentication endpoints**: Login, registration, password reset

### NOT in Scope
- **Chat/AI endpoints**: These remain in the original tutoria-api

### Migration Order
1. Modules
2. Universities
3. Other management entities (layer by layer)
4. Authentication flows

## Key Differences from Original API
- .NET 10 instead of Python/Flask
- PascalCase/camelCase instead of snake_case
- EF Core with Repository pattern instead of direct DB access
- Service layer for business logic
- Onion architecture with clear separation of concerns

## Important Architecture Decisions

### Student User Type - NO LOGIN REQUIRED
**CRITICAL:** Students in the `Users` table (with `UserType = "student"`) are **data-only records** for analytics and tracking purposes.

**Key points:**
- ✅ Students are created to link chat interactions to real student identities
- ✅ Used for collecting data and analytics for professors
- ✅ Track which students are asking which questions
- ❌ Students **DO NOT** log into the Tutoria platform
- ❌ Students **DO NOT** need passwords
- ❌ No student authentication flows exist

**Implementation:**
- `User.HashedPassword` should be **nullable** for students
- Student records can be created via Excel import (username, email, studentId, etc.)
- Widget chat uses `student_id` parameter to link anonymous chat sessions to student records
- Professors see analytics per student without students ever logging in

**Example use case:**
1. Professor uploads Excel with student list (name, email, student_id)
2. Students are created in `Users` table with `UserType = "student"` and `HashedPassword = null`
3. Professor shares widget URL with `?module_token=XYZ&student_id=S123456`
4. Student uses widget (no login required)
5. Chat messages are linked to Student record via `student_id`
6. Professor sees analytics: "João Silva asked 15 questions about Chapter 3"

### TutorIA Estudantes (B2C student app) — students who DO log in
The rule above is about **institutional** students. The B2C app (mobile, repo `tutoria-student`) adds independent
students who sign up and log in themselves:
- They are `Users` (type `student`) of the **consumer University** (`University.IsConsumer`, code `TUTORIA-ESTUDANTES`,
  seeded idempotently by `DbSeederService.SeedStudentAppTenantAsync`), enrolled in its `ENEM` course (one Module per
  ENEM area) and, on the Universitário plan, in a personal Course whose Modules are their disciplines.
- Everything lives under `api/student-app` (`StudentAppController`): register/login (token refresh = `/api/auth/refresh`),
  profile, ENEM areas, guardian consent for minors (HTML page + `Consents` evidence), store age signal, agents
  (`StudentAgents`), disciplines + uploads (S3 + SQS extraction, same pipeline as module files), devices, plans/billing
  (RevenueCat → `StudentSubscriptions`), legal pages.
- Plan rules live in `Core/Constants/StudentApp.cs` and are mirrored by the Python API (`tutoria-api`
  `app/services/student_app/plans.py`) — keep them in sync. Errors use `StudentAppException` → `{ code, message }`.
- Config section `StudentApp` (SSM `/tutoria/{env}/StudentApp/*`): `PublicApiUrl`, `RevenueCatSecretKey`,
  `RevenueCatWebhookAuth`, `RevenueCatWebhookHmacSecret`, `BillingDevMode` (true only in dev), `ExpoAccessToken`,
  `DpoEmail`, `CompanyName`, `CompanyCnpj`.

### Course lifecycle (duration + auto-removal)
- `Course.DurationMonths` (1–24, set at creation in the dashboard). The clock starts at the first enrollment
  (never before `DurationSetAt`); students are unenrolled at end + 7-day leeway (+ "hold 7 days" extensions).
  Rules live in `Core/Utilities/CourseLifecycle.cs`; the daily Hangfire job is `CourseLifecycleService.RunDailyAsync`
  (12:00 UTC), deduped through `CourseLifecycleNotifications` (unique CourseId+Key).
- Emails go ONLY to professors assigned to the course: daily "no students for 3+ days while an access key exists",
  and a warning 7 days before removal. Removal never happens < 7 days after that warning actually went out.
- Course page actions (`api/courses/{id}/lifecycle/*`): assigned professor or any higher role in the university.
  "Not in use" = `DeactivatedAt` (listed greyed out, closed to students in the Python widget API, reversible);
  "remove from list" = `DeletedAt` soft delete (only once inactive; hidden from lists/detail, code reusable).
- tutoria-api (Python) reads `DeactivatedAt`/`DeletedAt` — deploy this migration before the Python side.

### Grading modes (feedback vs score)
- `University.InstitutionType` ("university" | "corporate") + `University.GradingMode` ("feedback" | "score").
  Rules in `Core/Utilities/GradingModes.cs`. Score = the AI suggests a grade; it is FORBIDDEN for MEC/CNE
  institutions, so it's only allowed on corporate institutions (DB check constraint `CK_Universities_GradingMode`),
  only set by super_admin via `PUT api/universities/{id}/grading-mode` (needs a contract ref, audit-logged).
- Each `GradingJob` snapshots the effective mode at creation. External jobs only get score when sent with the
  institution's own key (`tgk_…`), never the legacy shared key. The Moodle plugin reads
  `GET api/external/grading/{universityId}/config`. The worker re-checks the university before scoring and writes
  `ModelUsed`/`PromptVersion`. Deploy this API migration before the worker and the plugin.

### Score mode at MEC institutions ("guarded score")
- Resolução CNE/CP 1/2026: AI pre-correction is high risk, allowed only as preparation for the professor's own
  correction; whole-answer reading, no bulk validation/tacit approval (Art. 40 §1 X, §4; Art. 41 IX).
- A "university" may use score only with `University.ScoreAttestedAt` (+ `ScoreAttestationJson`): super admin records
  the institution's attestation (signatory, impact assessment, RIPD, students informed, contest channel, professor
  decides) in `PUT api/universities/{id}/grading-mode`. DB check `CK_Universities_GradingMode` allows score for
  corporate OR attested. `GradingModes.IsGuardedScore` = effective score at a non-corporate institution.
- Every client must, in guarded score: read before suggestion, never pre-fill the grade, confirm each answer by hand.
  Config for the Moodle plugin returns `educationInstitution`/`guardedScore`; Provas detail returns
  `assistantMode` (feedback | score | guarded_score). Corporate score stays the quick flow.
- Provas: `ExamAnswer.AnswerReadAt` (409 `read_first` before ticking an open answer), `SuggestedPoints` (written by
  tutoria-api) and `SuggestionDecision`; `api/exams/{id}/assistant-report` (agreement/bias monitoring);
  `ExamGradeAppeals` (students contest released corrections in the widget; `api/exams/{id}/appeals`, respond).

### AI grading corrections (pricing v3, replaced the per-quiz re-analysis limits 2026-12-18) + grading-only module
- 1 correction = one student's whole test. `CorrectionService` (rules in `Core/Pricing/CorrectionRules.cs`, pure) checks
  every grading payload (Moodle `api/external/grading`, dashboard `api/grading-jobs`) BEFORE the job exists: tests by
  Moodle attempt id (file without attempt ids: the student in that course+quiz), keys "course:{id}/quiz:{cmid}" +
  "attempt:{id}". A test's analyses = the highest count of any one answer since the last reset; answers never analysed
  (batches, "only new", per-question view) add no attempt. Limits per test: "PerStudentUnlimited" 6/day 15 total,
  Licensed and no contract 3/day 7 total. Only the first 10 open answers per test (later ones get
  `skip_reason: "question_limit"`; the worker writes "Não analisada"). Licensed balance = CorrectionsIncluded + top-ups −
  units (1 at a test's first analysis); new tests beyond it are left out in payload order. Tests at a limit or without
  balance are removed from the stored payload and listed in the 202 (`corrections`); nothing to run → 429
  `correction_attempt_limit` | `correction_allowance_exhausted` with `details.skipped`. Analyses are recorded under
  RequestRef "job:{id}"; tutoria-worker deletes them (and gives a first unit back) when the job or a student's test fails.
- Super admin: `api/universities/{id}/corrections` (overview), `/tests?source=&quizKey=`, `POST /reset` (reason ≥ 5,
  audit `ResetCorrectionAttempts`; a reset never refunds the unit). Plugin: `GET api/external/grading/{u}/{c}/corrections
  ?quizcmid=`; the old `/usage` route maps the new numbers for plugins < 1.12. Provas "Corrigir prova" writes the same
  ledgers from tutoria-api (source provas, 3 requests per test). The old `GradingAnswerFingerprints`,
  `GradingExtraAllowances` and `University.Grading*ReanalysisLimit` stay as history only (no code reads them).
- `University.HasTutorChat` (default true): false = grading-only customer; tutoria-api refuses the widget
  (`tutor_not_contracted`). Deploy this migration before tutoria-api.

### Provas (graded exams) module
- `University.HasExams` (default false, super admin) switches the module on. Tables: `Exams`, `ExamQuestions`,
  `StudentExamPins`, `ExamAttempts`, `ExamAnswers`, `ExamIntegrityEvents` (migration `AddExamsModule`).
- This API = professor side (`api/exams`, `ExamService`): exams, questions, practice-bank warning (409 `bank_match`,
  similarity in `Core/Utilities/ExamRules.cs`), lock once attempts exist (409 `exam_locked`), results with integrity
  summaries, per-student 6-digit PINs (BCrypt, shown once, optional e-mail). Errors 403 `exams_not_contracted`.
- tutoria-api (Python, `app/services/exams.py` + `widget_exams.py`) = student side in the widget: PIN → exam token,
  attempts, autosave, integrity signals, MC auto-score, and the tutor lock (423 `exam_in_progress`).
  `ExamRules.Status` is mirrored there — keep both in sync. Deploy this migration before tutoria-api.
- Integrity data are signals, never verdicts (Resolução CNE/CP 1/2026): nothing is sanctioned automatically.
- CNE review 2026-12-09 (owner decisions): at every education institution (non-corporate), in ANY grading mode,
  an answered open question is confirmed only by a reviewer who marked it read (`ExamAnswer.AnswerReadByUserId ==`
  current user; `ExamRules.ReadRequired`); approve refuses unread answered open questions (409 `read_first`); the
  review payload hides `aiDraft`/`suggestedPoints` until `readByMe`. Professors (non-admin) work only on Provas of
  courses they're assigned to (ProfessorCourses); managers/tutors/coordinators keep the institution. An installed AI
  extension is listed but doesn't set "Vale conferir". Grade files never carry integrity signals, and per-question
  points of open answers appear only once confirmed. Every answer confirmation is audit-logged (`ReviewExamAnswer`).
- Phase 2 (migration `AddExamReview`): human review in the dashboard's separate window. Per answer the professor gives
  points + comment and ticks "Conferida" (`ExamAnswer.ReviewedPoints/ReviewedAt`, blank questions get a row on
  review); `approve` only when every question of the attempt is checked (409 `review_incomplete`), sums
  `FinalScore`; `release` publishes approved attempts (`ReleasedAt`; the widget shows only released grades);
  `reopen` hides the grade again. Never bulk-approve. tutoria-api writes `ExamAnswer.AiDraftJson` (assistant help on
  open answers, max `ExamRules.MaxAiDraftsPerAnswer`) and `ExamQuestion.SentToBankQuizId` (closed question → bank).
- Phase 3 (migration `AddExamGradeDeliveries`): exports + sending released grades out.
  `GET api/exams/{id}/gradebook` (JSON, the dashboard builds the PDF) and `export?format=csv|xlsx` (CSV = Excel pt-BR:
  BOM, `;`, decimal comma, formula-safe; XLSX by `Infrastructure/Export/SimpleXlsxWriter`, no spreadsheet library).
  Releasing/reopening queues rows in `ExamGradeDeliveries` (outbox); Hangfire `exam-grade-deliveries` (every minute)
  sends them with retries (`GradeDeliveryRules.Backoff`). Channels: "rest" = the institution's https endpoint
  (`University.GradePushUrl/Enabled`, `api/universities/{id}/grade-push`, AdminOrAbove + same institution), one signed
  POST per attempt, `X-Tutoria-Signature = sha256=hex(HMAC(secret, "{timestamp}.{body}"))`; the secret is NEVER stored:
  `GradePush.DeriveSecret(GradePush:SigningKey ?? Jwt:SecretKey, universityId, GradePushSecretVersion)` (rotating
  the server key changes every institution's secret). "lti" = LTI AGS into the LMS gradebook of every LMS course
  mapped to the Tutoria course whose launch carried the AGS claim (`LtiContextMapping.AgsLineItemsUrl/AgsScopes/
  NrpsMembershipsUrl`, saved on launch): one line item per exam (resourceId `tutoria-exam-{id}`), students matched
  through NRPS by matrícula (= `lis_person_sourcedid`, Moodle idnumber) then e-mail, best released score sent.
  Outbound calls use the "GradeDelivery" HttpClient: public IPs only (checked after DNS), no redirects.
- Secrets (2026-12-09): grade-push secrets derive ONLY from `GradePush:SigningKey` (no JWT fallback; missing → grade push
  503 `grade_push_unavailable`, changing it changes every institution's secret). The LTI tool private key is encrypted at
  rest (AES-GCM, Kid as AAD, `enc:v1:` prefix) with `Lti:KeyEncryptionKey` (base64 of 32 bytes); without it LTI keeps
  working on plain keys with a warning, and startup encrypts plain rows once it is set. Both are set by hand in
  SSM `/tutoria/{env}/...` / Key Vault — never in git.

### Tenant isolation (ITenantScoped)
- New entities that belong to one institution implement `ITenantScoped` (`int UniversityId`). The context then filters
  them by institution on every query and `TenantWriteGuard` refuses saves for another institution or a move between
  institutions. A unit test (`TenantArchitectureTests`) fails when a new entity with a required `UniversityId` skips it;
  the legacy list there only shrinks.
- `ITenantContext` (scoped) resolves the institution from the token's `UniversityId` claim. Deny by default: with no
  institution and no elevation, tenant-scoped entities return nothing and cannot be saved. Super admins are NOT elevated
  automatically. Use `tenant.Use(universityId)` to act for one institution (background jobs, API-key endpoints, a super
  admin working on one institution) and `tenant.Elevate(reason)` for work that is cross-institution by nature; both are
  `using` scopes. Staff of another institution get `TenantViolationException`.
- A context built without a tenant context (`new TutoriaDbContext(options)`: design-time tools, older tests) is
  unfiltered. The container always uses the constructor with `ITenantContext` (`TenantWiringTests`).
- "May this staff member work on this discipline?" has one answer: `ICourseAccessService` (`GetScopeAsync` gives the
  same rule as a list filter). New features call it instead of repeating the rule. `ExamService`,
  `ModuleAccessTokenService` and `CourseContentService` use it. Still on their own, different rules (leave them until their rule is meant to
  change): `AssignmentService`, `CourseEventService`, `CalendarImportJobService`, `FileService` (any staff of the
  institution, no assignment check), `CourseLifecycleService.CanManageAsync`, `ModuleService`,
  `VideoTranscriptionService` (institution admin read from the token, not the database).
- Existing entities are not scoped yet, so nothing changed for current endpoints.

### Cross-tenant integration tests (tests/TutoriaApi.Tests.Integration)
- Real API (`WebApplicationFactory<Program>`) + PostgreSQL in Docker (Testcontainers, `postgres:16-alpine`); all
  migrations run on a fresh database. `TwoInstitutions` seeds A and B (every name of B carries "ZZB").
- `CrossTenantSweepTests` walks every GET/PUT/DELETE with an id of B (path or query, found through ApiExplorer) using A's
  manager, professor and admin-professor tokens: path-addressed must answer 403/404, nothing may answer 2xx with B's data
  or 5xx. New endpoints are covered automatically; a new route parameter name needs a line in `IdFor`.
- Run locally (Docker running): `dotnet test tests/TutoriaApi.Tests.Integration`. CI skips them
  (`--filter "Category!=Integration"` in pipeline.yml) to save Actions minutes — run them before pushing.
- Leaks the sweep found and that are fixed (2026-12-14): access keys (`api/ModuleAccessTokens/{id}` get/put/delete and
  create on another institution's module), professors (delete, password change, update by an admin professor, course
  ids), professor agents (list/status with `?universityId=`, agent files, create for another institution's professor,
  agent files via `api/files/*`), permissions of another institution's users (read and replace), user detail and
  memberships (`api/users/{id}`, `/universities`), file status (`PUT api/files/{id}/status`).

### Course outline ("Conteúdo": module order, course assistant, task placement, reprocess)
- Migration `AddCourseOutline`. `Module.Position` (backfilled per course by name, then id; new modules = max + 1):
  a course's modules are listed by position, then name (course detail `modules` = active modules only,
  `GET api/modules?courseId=`). `PUT api/courses/{courseId}/modules/order { moduleIds }` = exactly the course's active
  modules, each once (else 400 `invalid_module_order`), 204; audit `ReorderModules`.
- `Course.AssistantInstructions` = course-wide default. Effective instructions of a module (rule in
  `Core/Utilities/AssistantInstructionsRule.cs`, mirrored in Python `tutoria_shared/utils/assistant_instructions.py`):
  module `SystemPrompt` if non-blank, else the course text if non-blank, else the built-in default of the caller.
  `SystemPrompt` stays NOT NULL: "" = follow the course (allowed on create and update; null on update = unchanged).
  `GET/PUT api/courses/{id}/assistant`; audit `UpdateAssistantInstructions` (module prompt changes: `Update` Module;
  the controller edits a copy so the service sees the change). Max 20,000 characters (400 `instructions_too_long`).
  Staff home `hasAssistantInstructions` counts the course text too.
- `Assignment.ModuleId` (nullable, FK SET NULL; soft-deleting a module also clears it) is placement only: the course
  owns the task. Create (`ModuleId` form field) and update (`moduleId`: absent = unchanged, null = clear) refuse a module
  of another course (400 `module_not_in_course`); `GET api/assignments?courseId=&moduleId=` filters.
- `POST api/files/{id}/reprocess`: one module file back to pending + re-queued (extraction, or the transcription of a
  YouTube file); 503 `reprocess_unavailable` (status restored) when the queue refuses. The worker skips "ready" files,
  so the status is reset BEFORE the job is sent.
- New endpoints use `ICourseAccessService` (`CourseContentService`); the sweep covers the GET/PUTs, POST reprocess is
  checked in `CourseOutlineTests`. Deploy this migration before tutoria-api/tutoria-worker (they map the new columns).

### Staff home and corrections inbox (`api/staff`)
- `StaffController` → `StaffWorkspaceService` → `StaffWorkspaceRepository` (grouped queries, no N+1). Scope =
  `ICourseAccessService.GetScopeAsync`: professors their assigned disciplines (all of the institution when institution
  admin in the database), manager/coordinator/tutor their institution (a requested `universityId` is ignored), super
  admin only with `?universityId=` (else empty lists).
- `GET api/staff/home`: up to 200 disciplines by name with counts + setup checklist (`hasAccess` = active, unexpired
  module key or an LTI context mapping), 10 oldest pending corrections + total, next 14 days (max 20): published
  assignment due dates, open/close of visible scheduled exams, calendar events not tied to an assignment.
  `nextDeadline` comes from the same 14-day window.
- `GET api/staff/corrections?courseId=&kind=exam_attempt|appeal&page=&size=` (size ≤ 100): attempts submitted/expired
  (or in progress past the deadline) with review pending, plus open grade appeals; Provas institutions only; oldest
  first. A `courseId` out of reach answers 403/404, never an empty 200.

### Professors creating disciplines (`University.AllowProfessorCourseCreation`)
- Default false. `PUT api/universities/{id}/settings/course-creation { allow }`: managers of that institution or super
  admins, audit `UpdateCourseCreationSetting`. Shown as `allowProfessorCourseCreation` in university DTOs.
- `POST api/courses` uses policy `AdminOrAboveOrProfessor`: AdminOrAbove callers as before; a professor only through
  `CourseService.CreateAsProfessorAsync` (own institution, setting on) and is assigned to the new discipline
  (audit `AssignProfessor`). Otherwise 403 `course_creation_not_allowed`.

### Staff MFA (TOTP)
- RFC 6238 in `Core/Utilities/Totp.cs` (SHA1, 6 digits, 30 s, ±1 step, a used step never accepted again), no package.
  Secrets AES-GCM encrypted (`Core/Utilities/SecretBox.cs`, AAD `mfa:{userId}`) with `Mfa:SecretEncryptionKey`
  (base64 of 32 bytes, SSM `/tutoria/{env}/Mfa/SecretEncryptionKey` / Key Vault `Mfa--SecretEncryptionKey`). Key missing
  or invalid = "unavailable": status says so, setup 503 `mfa_unavailable`, login of a user with MFA 503 (fail closed).
  Changing the key locks out every MFA user until a super admin resets them. Never reuse another key for it.
- Tables `UserMfas`, `UserMfaBackupCodes` (10 codes, BCrypt), `MfaLoginChallenges` (opaque token stored as SHA-256,
  5 minutes, single use, attempts reserved atomically: max 5 wrong codes).
- Endpoints (`MfaController`): `GET api/auth/mfa/status`, `POST setup` (staff only, pending until enable),
  `POST enable {code}` → backup codes once, `POST disable {code}` (TOTP or backup code), `POST api/users/{id}/mfa/reset`
  (super admin). Audit: `MfaEnabled`, `MfaDisabled`, `MfaReset`, `MfaBackupCodeUsed`.
- Token entry points: `POST api/auth/login` (password) returns `{ mfaRequired, mfaToken }` and no tokens when MFA is on;
  `POST api/auth/mfa/verify { mfaToken, code }` returns the normal login payload. Refresh and switch-university come
  from an already verified session and are unchanged. Registration/activation/invitation create new users (no MFA yet);
  `api/student-app/login` is consumer students only; `api/auth/token` is API clients. The staff matrícula login into the
  widget lives in tutoria-api (Python) and issues a widget-only token the dashboard does not accept; it does not ask
  for the second factor yet.
- Response bodies of `api/auth/*`, MFA, API keys and access keys are never written to the request log.

### "Entrar como" (impersonation)
- `POST api/auth/impersonate { userId, reason }` (reason ≥ 5): super admin → any active staff member who is not a super
  admin; manager → active professors/tutors/platform coordinators of the same institution (roles and institution read
  from the database). Never students, never oneself, never from an impersonated token. Returns `{ accessToken,
  expiresAt, user }`: the target's claims + `impersonator_id`, `impersonator_name`, `impersonation_session_id`; 60 min,
  no refresh token. `ImpersonationSessions` table; the bearer handler (and `validate-token`) refuse a token whose
  session ended or expired. `POST api/auth/impersonate/stop` ends it. Audit `ImpersonationStarted` (with reason) and
  `ImpersonationEnded`.
- `[NotDuringImpersonation]` (403 `not_during_impersonation`): password change/reset, `PUT api/auth/me` (e-mail),
  switch-university, every MFA endpoint, impersonate, API-key creation, deleting users/professors/students,
  user/professor password changes.
- Every audit entry written during an impersonated request stores `AuditLog.ImpersonatorUserId` (also in the audit DTO).
  `GET api/auth/me` returns `impersonator: { id, name } | null`.

### JWT signing (RS256 + JWKS, off by default)
- `Infrastructure/Helpers/JwtSigningKeys` (singleton, read once at startup so issuer and validator agree). Nothing
  configured = HS256 with `Jwt:SecretKey`, exactly as before, `GET /.well-known/jwks.json` → `{ "keys": [] }`.
- With `Jwt:RsaPrivateKeyPem` (RSA ≥ 2048, PKCS#1 or PKCS#8 PEM; `\n` escapes accepted) and `Jwt:RsaKeyId` both set:
  new tokens are RS256 with that kid, validation accepts RS256 and HS256 (transition), JWKS publishes the public key.
  A half or invalid configuration leaves RS256 off with an error in the log. Changing the key needs a restart. Before
  switching it on, every service that verifies our tokens with the shared secret must read the JWKS instead.

### Pricing v3 (contracts, Calculadora, usage ledgers)
- One catalog (`Core/Pricing/PricingCatalog.cs`) and one pure engine (`PricingCalculator`, decimal only). Modes:
  "PerStudentUnlimited" ("Por aluno, sem limite": R$ 6 chat only / R$ 7 both / R$ 4 grading only, minimums
  4,80/6,00/3,50) and "Licensed" ("Licenciado": platform ceil(4990 ÷ students) + chat ceil(expected × 0,04) +
  grading ceil(corrections × 0,80 ÷ 12), EACH block rounded up before adding; limit 50/100/200 → expected 10/30/60;
  corrections 16/24/32/48/60). Floor = ceil(2495 ÷ students), only the platform block is negotiable. Every owner value
  is a test in `PricingCalculatorTests` — never change a number without the owner.
- Internals (blocks, 4.990, expected messages, minimums, break-even, AI costs) are super admin only: `api/pricing/*`
  and contracts are `SuperAdminOnly`, and simulate/simulation reads redact them unless `includeInternal=true`.
  University admins only ever get their mode, per-type prices, limits and usage.
- `UniversityContracts` (tenant-scoped, one `active` per institution by partial unique index, `FormulaSnapshot` jsonb
  "v3"): the server recomputes every value; a value that differs and isn't in `ManualFields` → 400 `tampered_value`;
  below the minimum → 400 `below_minimum` unless `confirmBelowMinimum` (audit `PriceBelowMinimumConfirmed`); setup not
  charged or not R$ 10.000 → 400 `setup_override_required` unless confirmed (audit `SetupOverrideConfirmed`). Contracts
  never end or renew by themselves (finance ends them: `POST .../end`). `MessageCapScope`: "student" (each student up
  to the limit + daily limit) or "institution" (pool = limit × chat students per month, NO daily limit); same price.
  `ContractTopUps` = extra corrections at R$ 0,80, super admin only. No contract = today's behaviour.
- `PricingSimulations` (Calculadora saves, `Number` from sequence `PricingSimulationNumbers`, results recomputed on save).
- Ledgers surviving the 90-day chat purge, written in both modes: `StudentMonthlyChatUsages` (user + Brasília month,
  written by tutoria-api), `CorrectionLedgers` (one per student test: 1 unit at the first analysis, re-grades inside it)
  and `CorrectionAnalyses` (per answer; a test's analyses = the highest count of any answer: 3 per rolling 24 h, 7 total).
  Deploy migration `AddPricingContracts` before any Python code that reads or writes them.
- Usage (phase 5, `UsageService`, rules in `Core/Pricing/UsageRules.cs`): `GET api/universities/{id}/usage` (policy
  `BillingAccess` = super admin or subscription:manage; another institution's staff → 403 from the tenant scope): mode,
  prices, limits, corrections total/used/left + projected run-out (left ÷ average daily units of the last 30 days, or
  since the contract started; `runsOutAfterEnd`), this month's chat (students using vs contracted, at the limit, pool),
  and banner `alerts`. Counts only — never the formula or percentages. Hangfire `usage-alerts` (daily 12:00 UTC):
  corrections 70% / 90% / none left once per contract (a top-up below a threshold re-arms it), more students than
  contracted once a month (never a block), institution pool 70/90/100% once per month; `usage-monthly-report` (1st):
  last month's report. Licensed only. Recipients: active staff of the institution with subscription:manage (their
  language) + `Usage:TutoriaAlertEmail` (default servico@tutoria40.com.br; counts only, no student names). Dedupe table
  `UsageAlertNotifications` (unique ContractId + Key).

### Unified Users Table Strategy
**Decision:** Use ONLY the `Users` table for all user types (student, professor, super_admin)

**Legacy tables to be removed:**
- `Students` table (DbSet<Student>)
- `Professors` table (DbSet<Professor>)
- `SuperAdmins` table (DbSet<SuperAdmin>)

**Rationale:**
- Single source of truth prevents data inconsistency
- Simpler codebase and maintenance
- Easier to add new user types in future
- Follows DDD principles with discriminator pattern

**Current state:** Legacy tables still exist in DbContext but should not be used in new code.

## Feature Toggles / Release Toggles

### When to Use Feature Toggles
**IMPORTANT**: Before implementing any new feature, evaluate if it requires a feature toggle.

**Ask the user if a release toggle is required when:**
- The feature is a **breaking change** (changes existing behavior)
- The feature is a **large change** (impacts multiple modules/services)
- The feature depends on **external services** that may not be configured (AWS, third-party APIs)
- The feature is **experimental** or needs gradual rollout
- The feature could cause **performance impact** or stability issues

**How to implement feature toggles:**
1. Add configuration setting in `appsettings.json`:
   ```json
   {
     "FeatureToggles": {
       "NewFeatureEnabled": false
     }
   }
   ```

2. Create configuration class:
   ```csharp
   public class FeatureToggles
   {
       public bool NewFeatureEnabled { get; set; }
   }
   ```

3. Register in `Program.cs`:
   ```csharp
   builder.Services.Configure<FeatureToggles>(
       builder.Configuration.GetSection("FeatureToggles"));
   ```

4. Inject and use in controllers/services:
   ```csharp
   private readonly IOptions<FeatureToggles> _featureToggles;

   if (_featureToggles.Value.NewFeatureEnabled)
   {
       // New feature logic
   }
   else
   {
       // Fallback or skip
       _logger.LogDebug("Feature disabled, skipping...");
   }
   ```

### Development Workflow

#### Before Starting a New Feature
1. **Identify if it's a breaking/large change**
2. **Ask the user**: "This appears to be a [breaking/large] change. Would you like me to implement a feature toggle for this?"
3. **Wait for confirmation** before proceeding
4. **If yes**: Add feature toggle to configuration and wrap implementation
5. **If no**: Proceed with direct implementation

## Documentation Guidelines

### 🚫 CRITICAL RULE: DO NOT CREATE DOCUMENTATION FILES

**ABSOLUTELY DO NOT create ANY of the following files without EXPLICIT user request:**
- ❌ Implementation plans (`*_PLAN.md`, `*_IMPLEMENTATION.md`, `*_STRATEGY.md`)
- ❌ Summary documents (`SETUP_SUMMARY.md`, `*_SUMMARY.md`, `IMPLEMENTATION_SUMMARY.md`)
- ❌ Roadmap/vision documents (`ROADMAP.md`, `STRATEGIC_*.md`, `FEATURE_IDEAS.md`)
- ❌ Guide documents (`*_GUIDE.md`, `AUTHENTICATION_GUIDE.md`, etc.)
- ❌ Architecture documents (unless explicitly requested)
- ❌ Checklist documents (`*_CHECKLIST.md`)
- ❌ Any other markdown files

**The ONLY exceptions** (files you CAN update without asking):
1. ✅ `TODO.md` - Update with new tasks or mark completed items
2. ✅ `CLAUDE.md` (this file) - Add technical guidelines only
3. ✅ `README.md` - Update project setup/quickstart info
4. ✅ Code comments and inline documentation

### Why This Rule Exists
- Documentation files multiply uncontrollably (we had 24+ at one point)
- Most planning docs become outdated immediately
- `TODO.md` is the single source of truth for tasks
- Swagger/OpenAPI provides API documentation
- Code should be self-documenting with good comments

### What to Do Instead
- **For planning**: Add tasks to `TODO.md` with implementation notes
- **For ideas**: Add to "Future Ideas" section in `TODO.md`
- **For completed work**: Mark items done in `TODO.md`, don't create summaries
- **For architecture**: Add notes to `CLAUDE.md` in relevant sections
- **For API docs**: Use XML comments + Swagger (auto-generated)

### User Explicitly Requested Documentation
If the user says "create a guide for X" or "write a plan for Y", then you can create it. Otherwise, DON'T.
