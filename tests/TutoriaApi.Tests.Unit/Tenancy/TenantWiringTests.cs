using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;
using TutoriaApi.Infrastructure.Tenancy;
using Xunit;

namespace TutoriaApi.Tests.Unit.Tenancy;

/// <summary>
/// The context has two public constructors. These tests pin which one the container uses,
/// because picking the wrong one would silently turn tenant isolation off.
/// </summary>
public class TenantWiringTests
{
    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddDbContext<TutoriaDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        return services.BuildServiceProvider(validateScopes: true);
    }

    [Fact]
    public void Container_BuildsTheContext_WithTheTenantContext()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<TutoriaDbContext>();

        Assert.False(context.TenantFilterBypassed);
        Assert.Null(context.CurrentTenantId);
    }

    [Fact]
    public void Container_ContextAndServices_ShareOneTenantContextPerScope()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var context = scope.ServiceProvider.GetRequiredService<TutoriaDbContext>();

        using (tenant.Use(5))
            Assert.Equal(5, context.CurrentTenantId);

        Assert.Null(context.CurrentTenantId);
    }

    [Fact]
    public void Container_SeparateScopes_DoNotShareTheTenant()
    {
        using var provider = BuildProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        using (first.ServiceProvider.GetRequiredService<ITenantContext>().Use(5))
        {
            Assert.Null(second.ServiceProvider.GetRequiredService<TutoriaDbContext>().CurrentTenantId);
        }
    }

    [Fact]
    public void Context_BuiltWithoutTenant_BypassesTheFilter()
    {
        var options = new DbContextOptionsBuilder<TutoriaDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        using var context = new TutoriaDbContext(options);

        Assert.True(context.TenantFilterBypassed);
    }
}
