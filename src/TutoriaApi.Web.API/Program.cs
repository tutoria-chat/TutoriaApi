using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Text;
using TutoriaApi.Infrastructure;
using TutoriaApi.Infrastructure.Middleware;
using AspNetCoreRateLimit;
using Hangfire;
using Hangfire.Dashboard;
using Hangfire.PostgreSql;
using TutoriaApi.Core.Interfaces;

var builder = WebApplication.CreateBuilder(args);

// =============================================================================
// Deployed config: AWS SSM (AWS_SSM_PREFIX=/tutoria/{env}/, on AWS) or Azure Key
// Vault (AZURE_KEYVAULT_URL, on Azure; "ConnectionStrings--TutoriaDb" is
// ConnectionStrings:TutoriaDb). Both set refuses to start; neither = appsettings
// (local dev). Either is re-read every 5 minutes.
// =============================================================================
Console.WriteLine(TutoriaApi.Web.API.Configuration.ConfigSource.Apply(builder.Configuration, Environment.GetEnvironmentVariable));

// Configure Kestrel to allow large file uploads (30MB)
builder.WebHost.ConfigureKestrel(serverOptions =>
{
    serverOptions.Limits.MaxRequestBodySize = 31457280; // 30 MB in bytes (30 * 1024 * 1024)
    serverOptions.Limits.RequestHeadersTimeout = TimeSpan.FromMinutes(5); // 5 minutes for slow connections
    serverOptions.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(5); // 5 minutes keep-alive
});

// Configure built-in logging (console output goes to CloudWatch on EB)
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();
builder.Logging.SetMinimumLevel(LogLevel.Information);
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);
builder.Logging.AddFilter("System", LogLevel.Warning);

// Add Rate Limiting
builder.Services.AddMemoryCache();
builder.Services.Configure<IpRateLimitOptions>(builder.Configuration.GetSection("IpRateLimiting"));
builder.Services.Configure<IpRateLimitPolicies>(builder.Configuration.GetSection("IpRateLimitPolicies"));
builder.Services.AddInMemoryRateLimiting();
builder.Services.AddSingleton<IRateLimitConfiguration, RateLimitConfiguration>();

// LTI 1.3 tool: options, release toggle, and the client used to fetch platform JWKS.
builder.Services.Configure<TutoriaApi.Core.Lti.LtiOptions>(
    builder.Configuration.GetSection(TutoriaApi.Core.Lti.LtiOptions.SectionName));
builder.Services.AddHttpClient(nameof(TutoriaApi.Infrastructure.Services.LtiService));

// Configure form options to allow large file uploads
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 31457280; // 30 MB
    options.ValueLengthLimit = 31457280;
    options.MultipartHeadersLengthLimit = 31457280;
});

// Add services to the container
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        // Configure enum serialization to use string values (e.g., "MathLogic" instead of 0)
        options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        // Use camelCase for JSON property names
        options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
    });

// Add HttpClient for VideoTranscriptionService (calls Python AI API)
builder.Services.AddHttpClient();

// Add HttpContextAccessor for CurrentUserService
builder.Services.AddHttpContextAccessor();

// TutorIA Estudantes (B2C student app)
builder.Services.Configure<TutoriaApi.Core.Constants.StudentAppOptions>(
    builder.Configuration.GetSection(TutoriaApi.Core.Constants.StudentAppOptions.SectionName));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpClient(nameof(TutoriaApi.Infrastructure.Services.StudentBillingService), c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHttpClient(nameof(TutoriaApi.Infrastructure.Services.StudentPushService), c => c.Timeout = TimeSpan.FromSeconds(15));
// Provas grades to the institution's endpoint and the LMS gradebook: URLs come from institution
// admins and LMS launches, so only public addresses (checked after DNS, on every connection) and
// no redirects.
builder.Services.AddHttpClient(TutoriaApi.Infrastructure.Services.GradeDeliveryService.HttpClientName,
        c => c.Timeout = TimeSpan.FromSeconds(20))
    .ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ConnectCallback = async (context, cancellationToken) =>
        {
            var addresses = await System.Net.Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
            var target = addresses.FirstOrDefault(TutoriaApi.Core.Utilities.GradePush.IsPublic)
                ?? throw new System.Net.Http.HttpRequestException($"Endereço não permitido: {context.DnsEndPoint.Host}");
            var socket = new System.Net.Sockets.Socket(target.AddressFamily, System.Net.Sockets.SocketType.Stream,
                System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new System.Net.IPEndPoint(target, context.DnsEndPoint.Port), cancellationToken);
                return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    });

builder.Services.AddEndpointsApiExplorer();

// Add Health Checks
builder.Services.AddHealthChecks()
    .AddDbContextCheck<TutoriaApi.Infrastructure.Data.TutoriaDbContext>(
        name: "database",
        failureStatus: Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Degraded,
        tags: new[] { "db", "sql" })
    .AddDbContextCheck<TutoriaApi.Infrastructure.Data.TutoriaDbContext>(
        name: "database-ready",
        failureStatus: Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Unhealthy,
        tags: new[] { "ready" });

// Configure JWT Authentication
var jwtSettings = builder.Configuration.GetSection("Jwt");
var secretKey = jwtSettings["SecretKey"] ?? throw new InvalidOperationException("JWT SecretKey not configured");
// Signing/validation keys, read once: HS256 as always; RS256 + JWKS only when Jwt:RsaPrivateKeyPem and
// Jwt:RsaKeyId are set. The same snapshot signs (JwtService) and validates (here), so they never disagree.
var signingKeys = TutoriaApi.Infrastructure.Helpers.JwtSigningKeys.FromConfiguration(builder.Configuration,
    LoggerFactory.Create(b => b.AddConsole()).CreateLogger("JwtSigningKeys"));
builder.Services.AddSingleton(signingKeys);
Console.WriteLine(signingKeys.RsaEnabled
    ? $"[JWT] RS256 signing on (kid {signingKeys.Rsa!.KeyId}); HS256 still accepted"
    : "[JWT] HS256 signing (RS256/JWKS not configured)");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey)),
            ValidateIssuer = true,
            ValidIssuer = jwtSettings["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwtSettings["Audience"],
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
        if (signingKeys.RsaEnabled)
        {
            // Transition: RS256 tokens (kid) and the HS256 tokens issued before the switch.
            options.TokenValidationParameters.IssuerSigningKeys = signingKeys.ValidationKeys;
            options.TokenValidationParameters.ValidAlgorithms =
                new[] { SecurityAlgorithms.HmacSha256, SecurityAlgorithms.RsaSha256 };
        }
        options.Events = new JwtBearerEvents
        {
            // "Entrar como" tokens die with their session (stop, or 60 minutes); others are untouched.
            OnTokenValidated = async context =>
            {
                var principal = context.Principal;
                if (principal?.HasClaim(c => c.Type == TutoriaApi.Core.Constants.ImpersonationClaims.ImpersonatorId) != true)
                    return;
                var sessionClaim = principal.FindFirst(TutoriaApi.Core.Constants.ImpersonationClaims.SessionId)?.Value;
                var impersonation = context.HttpContext.RequestServices.GetRequiredService<IImpersonationService>();
                if (!int.TryParse(sessionClaim, out var sessionId) || !await impersonation.IsSessionActiveAsync(sessionId))
                    context.Fail("The impersonation session has ended");
            },
        };
    });

// Configure Authorization Policies
builder.Services.AddAuthorization(options =>
{
    // Helper: super_admin always passes regardless of permissions claim state.
    // This is a defense-in-depth safeguard — if the RolePermissions table hasn't
    // been seeded yet, the JWT permissions claim will be empty, but super_admin
    // should never be locked out of any endpoint.
    Func<AuthorizationHandlerContext, bool> isSuperAdmin = (context) =>
        context.User.FindFirst("type")?.Value == "super_admin";

    // Helper to check permission codes in the JWT's "permissions" claim
    Func<AuthorizationHandlerContext, string, bool> hasPermission = (context, permissionCode) =>
    {
        var permissionsClaim = context.User.FindFirst("permissions")?.Value;
        if (string.IsNullOrEmpty(permissionsClaim)) return false;
        try
        {
            var permissions = System.Text.Json.JsonSerializer.Deserialize<List<string>>(permissionsClaim);
            return permissions?.Contains(permissionCode) ?? false;
        }
        catch { return false; }
    };

    // SuperAdmin-only: requires universities:read (only super_admins have global university access)
    options.AddPolicy("SuperAdminOnly", policy =>
        policy.RequireAssertion(context =>
            isSuperAdmin(context) || hasPermission(context, "universities:read")));

    // AdminOrAbove: requires staff:create permission (managers and super_admins)
    options.AddPolicy("AdminOrAbove", policy =>
        policy.RequireAssertion(context =>
            isSuperAdmin(context) || hasPermission(context, "staff:create")));

    // BillingAccess: contract usage (pricing v3) — super admins or subscription:manage; the institution itself is
    // checked by the tenant scope in UsageService.
    options.AddPolicy("BillingAccess", policy =>
        policy.RequireAssertion(context =>
            isSuperAdmin(context) || hasPermission(context, "subscription:manage")));

    // AnalyticsAccess: requires analytics:read permission
    options.AddPolicy("AnalyticsAccess", policy =>
        policy.RequireAssertion(context =>
            isSuperAdmin(context) || hasPermission(context, "analytics:read")));

    // AnalyticsViewer: the professor-safe analytics endpoints (the dashboard's
    // analytics page). Regular professors get in here WITHOUT analytics:read and are
    // limited to their assigned courses by IAnalyticsScopeService; admin-only
    // analytics (costs, usage, platform data) stay on AnalyticsAccess.
    options.AddPolicy("AnalyticsViewer", policy =>
        policy.RequireAssertion(context =>
            isSuperAdmin(context) || hasPermission(context, "analytics:read")
            || context.User.FindFirst("type")?.Value == "professor"));

    // AdminOrAboveOrProfessor: AdminOrAbove, plus professors (course creation, when their institution
    // allows it — the action decides). Everyone else is refused here, exactly as AdminOrAbove did.
    options.AddPolicy("AdminOrAboveOrProfessor", policy =>
        policy.RequireAssertion(context =>
            isSuperAdmin(context) || hasPermission(context, "staff:create")
            || context.User.FindFirst("type")?.Value == "professor"));

    // ProfessorOrAbove: requires students:read permission (all staff roles have it, students do not)
    // NOTE: courses:read was previously used but students also have it, allowing them to
    // satisfy ProfessorOrAbove and hit management endpoints. students:read is the correct
    // differentiator: all 5 staff roles (super_admin, manager, tutor, platform_coordinator,
    // professor) have it, but the student role does not.
    options.AddPolicy("ProfessorOrAbove", policy =>
        policy.RequireAssertion(context =>
            isSuperAdmin(context) || hasPermission(context, "students:read")));

    // Scope-based policies remain unchanged (they check JWT scopes, not permissions)
    options.AddPolicy("ReadAccess", policy =>
        policy.RequireClaim("scope", "api.read"));
    options.AddPolicy("WriteAccess", policy =>
        policy.RequireClaim("scope", "api.write"));
    options.AddPolicy("AdminAccess", policy =>
        policy.RequireClaim("scope", "api.admin"));
    options.AddPolicy("ManageAccess", policy =>
        policy.RequireClaim("scope", "api.manage"));
});

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Tutoria API - Management & Authentication",
        Version = "v1",
        Description = "Unified API for Tutoria educational platform\n\n" +
                      "**Management API**: /api/* (Universities, Courses, Modules, Professors, Students)\n\n" +
                      "**Authentication API**: /api/auth/* (Login, Registration, Password Reset)"
    });

    // Fix Swagger schema conflicts for DTOs with same names from different assemblies
    options.CustomSchemaIds(type => type.FullName);

    // Add JWT Bearer authentication to Swagger
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "JWT Authorization header using the Bearer scheme. Enter 'Bearer' [space] and then your token. Example: 'Bearer eyJhbGci...'",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

// Add Infrastructure services (DbContext, Repositories, Services) - automatically registered!
builder.Services.AddInfrastructure(builder.Configuration);

// Add seeder service for development data
builder.Services.AddScoped<TutoriaApi.Infrastructure.Services.DbSeederService>();

// Add Hangfire services (background jobs) — skip if no connection string (avoids crash on startup)
var connectionString = builder.Configuration.GetConnectionString("TutoriaDb");
var hangfireEnabled = !string.IsNullOrEmpty(connectionString);

if (hangfireEnabled)
{
    builder.Services.AddHangfire(configuration => configuration
        .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
        .UseSimpleAssemblyNameTypeSerializer()
        .UseRecommendedSerializerSettings()
        .UsePostgreSqlStorage(options =>
            options.UseNpgsqlConnection(connectionString)));

    // The processing server, unless BackgroundJobs:Enabled=false: a warm standby
    // (Azure while AWS is primary) must not send the daily emails a second time.
    // Jobs enqueued meanwhile wait in storage for a server. Read at startup only:
    // flipping it needs a restart (part of the failover steps).
    if (builder.Configuration.GetValue("BackgroundJobs:Enabled", true))
    {
        builder.Services.AddHangfireServer(options =>
        {
            options.WorkerCount = 1; // One worker for background jobs
            options.ServerName = $"TutoriaApi-{Environment.MachineName}";
        });
    }
    else
    {
        Console.WriteLine("[Hangfire] BackgroundJobs:Enabled=false — no processing server (standby)");
    }
}
else
{
    Console.WriteLine("[Hangfire] ⚠️ Skipped — ConnectionStrings:TutoriaDb is not configured");
}

// CORS: the allowlist is dynamic — platform defaults + each institution's configured
// trusted origins (managed in the dashboard, cached in the DB). See
// TrustedOriginsProvider + DynamicCorsPolicyProvider.
builder.Services.AddCors();
builder.Services.AddSingleton<TutoriaApi.Core.Interfaces.ITrustedOriginsProvider,
    TutoriaApi.Infrastructure.Services.TrustedOriginsProvider>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Cors.Infrastructure.ICorsPolicyProvider,
    TutoriaApi.Web.API.Auth.DynamicCorsPolicyProvider>();

var app = builder.Build();

// Apply pending EF Core migrations on startup (self-healing fallback if pipeline migration was skipped)
using (var migrationScope = app.Services.CreateScope())
{
    var db = migrationScope.ServiceProvider.GetRequiredService<TutoriaApi.Infrastructure.Data.TutoriaDbContext>();
    var migrationLogger = migrationScope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    try
    {
        migrationLogger.LogInformation("[Migrations] Checking for pending EF Core migrations...");
        await db.Database.MigrateAsync();
        migrationLogger.LogInformation("[Migrations] Database is up to date.");
    }
    catch (Exception ex)
    {
        migrationLogger.LogCritical(ex, "[Migrations] FATAL: Failed to apply EF Core migrations. Aborting startup to prevent serving traffic against an out-of-sync database.");
        throw; // Crash the container — health check will fail and traffic won't be routed here
    }

    var seeder = migrationScope.ServiceProvider.GetRequiredService<TutoriaApi.Infrastructure.Services.DbSeederService>();
    await seeder.SeedEssentialDataAsync();

    // LTI tool private key at rest: encrypt plain rows once Lti:KeyEncryptionKey is set (never blocks startup).
    try
    {
        await migrationScope.ServiceProvider.GetRequiredService<TutoriaApi.Core.Interfaces.ILtiKeyProtectionService>()
            .EncryptExistingAsync();
    }
    catch (Exception ex)
    {
        migrationLogger.LogError(ex, "[LTI] Could not encrypt the LTI tool keys at rest");
    }

    // ChatStore / Jobs:Queue = postgres: the tables shared with tutoria-api and the
    // worker (tutoria-api docs/MULTICLOUD.md) come from the migrations above.
    var chatInPostgres = TutoriaApi.Infrastructure.Data.PostgresStores.ChatInPostgres(app.Configuration);
    var jobsInPostgres = TutoriaApi.Infrastructure.Data.PostgresStores.JobsInPostgres(app.Configuration);
    migrationLogger.LogInformation("[Stores] chat={Chat} jobs={Jobs} storage={Storage}",
        chatInPostgres ? "postgres" : "dynamodb", jobsInPostgres ? "postgres" : "sqs",
        TutoriaApi.Infrastructure.Services.StorageEndpoint.IsCustom(app.Configuration) ? "s3-compatible" : "aws-s3");
}

// Seed database with default API clients in development
if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var devSeeder = scope.ServiceProvider.GetRequiredService<TutoriaApi.Infrastructure.Services.DbSeederService>();
    await devSeeder.SeedApiClientsAsync();
}

// Configure the HTTP request pipeline
// Swagger enabled in all environments
app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "Tutoria API v1");
});

// Disable HTTPS redirection in development (breaks CORS preflight)
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseCors();

// Add global exception handler (should be early in the pipeline)
app.UseGlobalExceptionHandler();

// Add Hangfire Dashboard (for monitoring background jobs) — only if Hangfire was configured
if (hangfireEnabled)
{
    app.UseHangfireDashboard("/hangfire", new DashboardOptions
    {
        Authorization = new[] { new HangfireSuperAdminAuthFilter() },
        DashboardTitle = "Tutoria Background Jobs"
    });
}

app.UseRequestResponseLogging();
app.UseIpRateLimiting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

// Map health check endpoints
// Simple ping endpoint for load balancer
app.MapGet("/ping", () => Results.Ok(new { status = "healthy", timestamp = DateTime.UtcNow }));

// /health: liveness (the database only degrades it, so a DB outage doesn't restart
// the container). /health/ready: the database answers, else 503 — what a load
// balancer, Cloudflare or Container Apps' readiness probe checks.
app.MapHealthChecks("/health");
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
});

// Schedule recurring background jobs (only if Hangfire was configured)
if (hangfireEnabled)
{
    RecurringJob.AddOrUpdate<ITranscriptionRetryService>(
        "retry-failed-transcriptions",
        service => service.RetryFailedTranscriptionsAsync(),
        Cron.Daily(3)); // Run daily at 3:00 AM UTC

    RecurringJob.AddOrUpdate<IDataRetentionService>(
        "lgpd-data-retention-cleanup",
        service => service.RunCleanupAsync(),
        Cron.Weekly(DayOfWeek.Sunday, 2)); // Run weekly on Sundays at 2:00 AM UTC

    RecurringJob.AddOrUpdate<IGradeDeliveryService>(
        "exam-grade-deliveries",
        service => service.ProcessPendingAsync(),
        Cron.Minutely()); // Released Provas grades → institution REST endpoint + LMS gradebook (outbox, with retries)

    RecurringJob.AddOrUpdate<ICourseEventReminderService>(
        "course-event-reminders",
        service => service.ProcessRemindersAsync(),
        Cron.Hourly()); // Hourly: emails students about upcoming tests/assignments (deduped per event+slot)

    RecurringJob.AddOrUpdate<ICourseLifecycleService>(
        "course-lifecycle",
        service => service.RunDailyAsync(),
        Cron.Daily(12)); // 12:00 UTC = 09:00 America/Sao_Paulo: unused-course alerts, 7-day warnings, auto-removal

    RecurringJob.AddOrUpdate<IUsageService>(
        "usage-alerts",
        service => service.RunDailyAlertsAsync(),
        Cron.Daily(12)); // 12:00 UTC = 09:00 Brasília: corrections 70/90/0, students over contract, institution pool

    RecurringJob.AddOrUpdate<IUsageService>(
        "usage-monthly-report",
        service => service.RunMonthlyReportAsync(),
        "0 12 1 * *"); // 1st of the month, 09:00 Brasília: last month's tutor usage report (Licensed)

    RecurringJob.AddOrUpdate<IStudyPlanEmailService>(
        "study-plan-emails",
        service => service.SendPendingPlanEmailsAsync(),
        "*/10 * * * *"); // Every 10 min: emails freshly generated weekly study plans

    RecurringJob.AddOrUpdate<IStudyPlanEmailService>(
        "study-plan-daily-reminders",
        service => service.SendDailyRemindersAsync(),
        Cron.Daily(10)); // 10:00 UTC = 07:00 America/Sao_Paulo: today's tasks for opted-in students

    RecurringJob.AddOrUpdate<IGamificationNotificationService>(
        "streak-saver-nudges",
        service => service.SendStreakSaversAsync(),
        Cron.Daily(1)); // 01:00 UTC = 22:00 America/Sao_Paulo: save streaks before midnight

    RecurringJob.AddOrUpdate<IStudentPushService>(
        "student-app-streak-reminders",
        service => service.SendStreakRemindersAsync(),
        Cron.Daily(22)); // 22:00 UTC = 19:00 America/Sao_Paulo: TutorIA Estudantes push nudge
}

// Log registered services on startup
var logger = app.Services.GetRequiredService<ILogger<Program>>();
logger.LogInformation("🚀 Tutoria Unified API starting...");
logger.LogInformation("📦 Management API: /api/* (Universities, Courses, Modules, etc.)");
logger.LogInformation("🔐 Auth API: /api/auth/* (Login, Register, Password Reset)");
logger.LogInformation("🔄 Background Jobs: /hangfire (Transcription retry daily 3AM, LGPD data retention weekly Sun 2AM)");
logger.LogInformation("📦 All repositories and services auto-registered via DI");
logger.LogInformation("Environment: {Environment}", app.Environment.EnvironmentName);

app.Run();

// Hangfire dashboard authorization filter - ONLY Super Admins can access
public class HangfireSuperAdminAuthFilter : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var httpContext = context.GetHttpContext();

        // Must be authenticated
        if (!httpContext.User.Identity?.IsAuthenticated ?? true)
        {
            return false;
        }

        // Must have super_admin role
        return httpContext.User.IsInRole("super_admin");
    }
}
