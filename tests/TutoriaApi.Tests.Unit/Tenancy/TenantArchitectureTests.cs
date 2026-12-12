using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using Xunit;

namespace TutoriaApi.Tests.Unit.Tenancy;

/// <summary>
/// Keeps new tables from skipping tenant isolation: an entity that carries a required
/// <c>UniversityId</c> must implement <see cref="ITenantScoped"/>.
/// </summary>
public class TenantArchitectureTests
{
    /// <summary>
    /// Entities that existed before the tenant guard. Their services check the institution by hand.
    /// Remove a name from this list when the entity is moved onto ITenantScoped; never add to it.
    /// </summary>
    private static readonly HashSet<string> LegacyUnscoped = new()
    {
        "Course",
        "DailyAISummary",
        "GradingExtraAllowance",
        "LtiRegistration",
        "Major",
        "Professor",
        "ProfessorAgent",
        "Semester",
        "StudentExamPin",
        "StudentImportJob",
        "Subscription",
        "UniversityApiKey",
        "UniversityCourseTypeModel",
        "UniversityPersonalization",
        "UserUniversity",
    };

    private static IEnumerable<Type> EntitiesWithRequiredUniversity()
        => typeof(University).Assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.Namespace == typeof(University).Namespace)
            .Where(t => t.GetProperty("UniversityId")?.PropertyType == typeof(int));

    [Fact]
    public void EntitiesWithUniversityId_AreTenantScoped_OrKnownLegacy()
    {
        var offenders = EntitiesWithRequiredUniversity()
            .Where(t => !typeof(ITenantScoped).IsAssignableFrom(t) && !LegacyUnscoped.Contains(t.Name))
            .Select(t => t.Name)
            .OrderBy(n => n)
            .ToList();

        Assert.True(offenders.Count == 0,
            "These entities have a UniversityId but do not implement ITenantScoped: " + string.Join(", ", offenders));
    }

    [Fact]
    public void LegacyList_HasNoStaleNames()
    {
        var current = EntitiesWithRequiredUniversity()
            .Where(t => !typeof(ITenantScoped).IsAssignableFrom(t))
            .Select(t => t.Name)
            .ToHashSet();

        var stale = LegacyUnscoped.Where(name => !current.Contains(name)).OrderBy(n => n).ToList();

        Assert.True(stale.Count == 0,
            "Remove from the legacy list (already scoped or deleted): " + string.Join(", ", stale));
    }
}
