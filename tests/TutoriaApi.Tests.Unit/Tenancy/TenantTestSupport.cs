using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;
using TutoriaApi.Infrastructure.Tenancy;

namespace TutoriaApi.Tests.Unit.Tenancy;

/// <summary>A tenant-scoped entity that exists only in tests, standing in for future LMS tables.</summary>
public class TenantProbe : ITenantScoped
{
    public int Id { get; set; }
    public int UniversityId { get; set; }
    public string Label { get; set; } = string.Empty;
}

/// <summary>The real context plus the probe table, so the real filter and guard code runs.</summary>
public class ProbeDbContext : TutoriaDbContext
{
    public ProbeDbContext(DbContextOptions<ProbeDbContext> options, ITenantContext? tenant) : base(options, tenant)
    {
    }

    public DbSet<TenantProbe> Probes => Set<TenantProbe>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TenantProbe>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
        });
        base.OnModelCreating(modelBuilder);
    }
}

public static class TenantTestSupport
{
    public static IHttpContextAccessor Anonymous() => new HttpContextAccessor();

    public static IHttpContextAccessor SignedIn(string userType, int? universityId, int userId = 7)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Role, userType),
        };
        if (universityId.HasValue) claims.Add(new Claim("UniversityId", universityId.Value.ToString()));

        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")),
        };
        return new HttpContextAccessor { HttpContext = context };
    }

    public static TenantContext Tenant(IHttpContextAccessor accessor)
        => new(accessor, NullLogger<TenantContext>.Instance);

    public static TenantContext Staff(int universityId, string userType = UserTypes.Manager)
        => Tenant(SignedIn(userType, universityId));

    public static TenantContext SuperAdmin() => Tenant(SignedIn(UserTypes.SuperAdmin, null));

    public static TenantContext BackgroundJob() => Tenant(Anonymous());

    /// <summary>Contexts created with the same name share one in-memory database.</summary>
    public static ProbeDbContext Context(string database, ITenantContext? tenant)
        => new(new DbContextOptionsBuilder<ProbeDbContext>().UseInMemoryDatabase(database).Options, tenant);

    /// <summary>Seeds two rows for institution 1 and one row for institution 2, bypassing the guard.</summary>
    public static string SeededDatabase()
    {
        var database = Guid.NewGuid().ToString();
        using var seed = Context(database, tenant: null);
        seed.Probes.AddRange(
            new TenantProbe { Id = 1, UniversityId = 1, Label = "A-1" },
            new TenantProbe { Id = 2, UniversityId = 1, Label = "A-2" },
            new TenantProbe { Id = 3, UniversityId = 2, Label = "B-1" });
        seed.SaveChanges();
        return database;
    }
}
