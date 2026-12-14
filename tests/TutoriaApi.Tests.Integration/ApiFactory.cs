using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Tests.Integration;

/// <summary>
/// The real API (all middleware, policies, EF migrations) against a throwaway PostgreSQL in Docker.
/// One container and one seeded world for the whole collection.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string JwtSecret = "integration-tests-only-secret-key-0123456789abcdef";

    /// <summary>A throwaway MFA key for this test run (never a real one).</summary>
    public static readonly string MfaKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("tutoria_it")
        .WithUsername("tutoria")
        .WithPassword("tutoria")
        .Build();

    public TwoInstitutions World { get; private set; } = null!;

    /// <summary>Extra settings a derived fixture wants (read before the host starts).</summary>
    protected virtual IDictionary<string, string?> ExtraSettings => new Dictionary<string, string?>();

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        // Starting the host applies the migrations and seeds roles and permissions.
        _ = Services;
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TutoriaDbContext>();
        World = await TwoInstitutions.SeedAsync(db, scope.ServiceProvider);
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("IntegrationTest");
        builder.UseSetting("ConnectionStrings:TutoriaDb", _db.GetConnectionString());
        builder.UseSetting("Jwt:SecretKey", JwtSecret);
        builder.UseSetting("Jwt:Issuer", "TutoriaAuthApi");
        builder.UseSetting("Jwt:Audience", "TutoriaApi");
        builder.UseSetting("BackgroundJobs:Enabled", "false");
        builder.UseSetting("Mfa:SecretEncryptionKey", MfaKey);
        builder.UseSetting("Email:Enabled", "false");
        builder.UseSetting("Resend:ApiKey", "");
        builder.UseSetting("IpRateLimiting:GeneralRules:0:Limit", "1000000");
        builder.UseSetting("IpRateLimiting:GeneralRules:1:Limit", "1000000");
        foreach (var (key, value) in ExtraSettings)
            builder.UseSetting(key, value);
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
