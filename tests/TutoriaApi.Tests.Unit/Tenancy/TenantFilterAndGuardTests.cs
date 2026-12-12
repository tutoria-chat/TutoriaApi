using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Exceptions;
using Xunit;
using static TutoriaApi.Tests.Unit.Tenancy.TenantTestSupport;

namespace TutoriaApi.Tests.Unit.Tenancy;

/// <summary>
/// The promise the LMS tables rely on: a row of one institution is invisible to, and untouchable by,
/// every other institution, without each query having to remember it.
/// </summary>
public class TenantFilterAndGuardTests
{
    // ---------------- reads ----------------

    [Fact]
    public async Task Query_Staff_SeesOnlyOwnInstitution()
    {
        var database = SeededDatabase();
        await using var context = Context(database, Staff(universityId: 1));

        var labels = await context.Probes.OrderBy(p => p.Id).Select(p => p.Label).ToListAsync();

        Assert.Equal(new[] { "A-1", "A-2" }, labels);
    }

    [Fact]
    public async Task Query_OtherInstitution_SeesOnlyItsRows()
    {
        var database = SeededDatabase();
        await using var context = Context(database, Staff(universityId: 2));

        var labels = await context.Probes.Select(p => p.Label).ToListAsync();

        Assert.Equal(new[] { "B-1" }, labels);
    }

    [Fact]
    public async Task Query_ById_CannotReachAnotherInstitution()
    {
        var database = SeededDatabase();
        await using var context = Context(database, Staff(universityId: 1));

        Assert.Null(await context.Probes.FirstOrDefaultAsync(p => p.Id == 3));
        Assert.False(await context.Probes.AnyAsync(p => p.Label == "B-1"));
    }

    [Fact]
    public async Task Query_NoInstitutionResolved_SeesNothing()
    {
        var database = SeededDatabase();
        await using var context = Context(database, BackgroundJob());

        Assert.Empty(await context.Probes.ToListAsync());
    }

    [Fact]
    public async Task Query_SuperAdminWithoutScope_SeesNothing()
    {
        var database = SeededDatabase();
        await using var context = Context(database, SuperAdmin());

        Assert.Empty(await context.Probes.ToListAsync());
    }

    [Fact]
    public async Task Query_Elevated_SeesEveryInstitution_ThenFiltersAgain()
    {
        var database = SeededDatabase();
        var tenant = SuperAdmin();
        await using var context = Context(database, tenant);

        using (tenant.Elevate("platform report"))
            Assert.Equal(3, await context.Probes.CountAsync());

        Assert.Equal(0, await context.Probes.CountAsync());
    }

    [Fact]
    public async Task Query_SameContext_FollowsTheScopeInEffect()
    {
        var database = SeededDatabase();
        var tenant = BackgroundJob();
        await using var context = Context(database, tenant);

        using (tenant.Use(1))
            Assert.Equal(2, await context.Probes.CountAsync());
        using (tenant.Use(2))
            Assert.Equal(1, await context.Probes.CountAsync());
    }

    [Fact]
    public async Task Query_ContextWithoutTenant_IsUnfiltered()
    {
        // Design-time tools and tests of unrelated code build the context without a tenant.
        var database = SeededDatabase();
        await using var context = Context(database, tenant: null);

        Assert.Equal(3, await context.Probes.CountAsync());
    }

    // ---------------- writes ----------------

    [Fact]
    public async Task Add_WithoutInstitution_GetsTheOneInEffect()
    {
        var database = SeededDatabase();
        await using var context = Context(database, Staff(universityId: 2));
        var probe = new TenantProbe { Id = 10, Label = "new" };

        context.Probes.Add(probe);
        await context.SaveChangesAsync();

        Assert.Equal(2, probe.UniversityId);
    }

    [Fact]
    public async Task Add_ForAnotherInstitution_IsRefused()
    {
        var database = SeededDatabase();
        await using var context = Context(database, Staff(universityId: 1));

        context.Probes.Add(new TenantProbe { Id = 10, UniversityId = 2, Label = "smuggled" });

        await Assert.ThrowsAsync<TenantViolationException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Add_NoInstitutionResolved_IsRefused()
    {
        var database = SeededDatabase();
        await using var context = Context(database, BackgroundJob());

        context.Probes.Add(new TenantProbe { Id = 10, UniversityId = 1, Label = "orphan" });

        await Assert.ThrowsAsync<TenantViolationException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public void Add_SynchronousSave_IsGuardedToo()
    {
        var database = SeededDatabase();
        using var context = Context(database, Staff(universityId: 1));

        context.Probes.Add(new TenantProbe { Id = 10, UniversityId = 2, Label = "smuggled" });

        Assert.Throws<TenantViolationException>(() => context.SaveChanges());
    }

    [Fact]
    public async Task Add_Elevated_NeedsAnExplicitInstitution()
    {
        var database = SeededDatabase();
        var tenant = SuperAdmin();
        await using var context = Context(database, tenant);

        using (tenant.Elevate("import"))
        {
            context.Probes.Add(new TenantProbe { Id = 10, Label = "no institution" });
            await Assert.ThrowsAsync<TenantViolationException>(() => context.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Add_Elevated_WithInstitution_IsSaved()
    {
        var database = SeededDatabase();
        var tenant = SuperAdmin();
        await using var context = Context(database, tenant);

        using (tenant.Elevate("import"))
        {
            context.Probes.Add(new TenantProbe { Id = 10, UniversityId = 2, Label = "imported" });
            await context.SaveChangesAsync();
            Assert.Equal(4, await context.Probes.CountAsync());
        }
    }

    [Fact]
    public async Task Update_OwnRow_IsSaved()
    {
        var database = SeededDatabase();
        await using var context = Context(database, Staff(universityId: 1));
        var probe = await context.Probes.SingleAsync(p => p.Id == 1);

        probe.Label = "renamed";
        await context.SaveChangesAsync();

        Assert.Equal("renamed", (await context.Probes.SingleAsync(p => p.Id == 1)).Label);
    }

    [Fact]
    public async Task Update_RowLoadedWhileElevated_IsRefusedOutsideTheScope()
    {
        var database = SeededDatabase();
        var tenant = SuperAdmin();
        await using var context = Context(database, tenant);
        TenantProbe foreign;
        using (tenant.Elevate("lookup"))
            foreign = await context.Probes.SingleAsync(p => p.Id == 3);

        using (tenant.Use(1))
        {
            foreign.Label = "tampered";
            await Assert.ThrowsAsync<TenantViolationException>(() => context.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Update_AttachedRowOfAnotherInstitution_IsRefused()
    {
        var database = SeededDatabase();
        await using var context = Context(database, Staff(universityId: 1));

        context.Probes.Update(new TenantProbe { Id = 3, UniversityId = 2, Label = "tampered" });

        await Assert.ThrowsAsync<TenantViolationException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Update_MovingARowToAnotherInstitution_IsRefused_EvenElevated()
    {
        var database = SeededDatabase();
        var tenant = SuperAdmin();
        await using var context = Context(database, tenant);

        using (tenant.Elevate("maintenance"))
        {
            var probe = await context.Probes.SingleAsync(p => p.Id == 1);
            probe.UniversityId = 2;
            await Assert.ThrowsAsync<TenantViolationException>(() => context.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Delete_RowOfAnotherInstitution_IsRefused()
    {
        var database = SeededDatabase();
        await using var context = Context(database, Staff(universityId: 1));

        context.Probes.Remove(new TenantProbe { Id = 3, UniversityId = 2 });

        await Assert.ThrowsAsync<TenantViolationException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Delete_OwnRow_IsSaved()
    {
        var database = SeededDatabase();
        await using var context = Context(database, Staff(universityId: 1));

        context.Probes.Remove(await context.Probes.SingleAsync(p => p.Id == 2));
        await context.SaveChangesAsync();

        Assert.Equal(1, await context.Probes.CountAsync());
    }
}
