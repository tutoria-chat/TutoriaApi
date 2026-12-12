using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using TutoriaApi.Core.Exceptions;
using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Infrastructure.Tenancy;

/// <summary>
/// Runs before every save: a tenant-scoped row can only be created, changed or deleted for the
/// institution in effect, and can never move between institutions.
/// </summary>
public static class TenantWriteGuard
{
    public static void Enforce(ChangeTracker changeTracker, ITenantContext tenant)
    {
        foreach (var entry in changeTracker.Entries<ITenantScoped>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
                continue;

            var name = entry.Metadata.ClrType.Name;
            var universityProperty = entry.Property(e => e.UniversityId);

            if (entry.State != EntityState.Added && universityProperty.IsModified
                && universityProperty.OriginalValue != universityProperty.CurrentValue)
            {
                throw new TenantViolationException($"{name} cannot be moved to another institution");
            }

            if (tenant.IsElevated)
            {
                if (entry.State == EntityState.Added && entry.Entity.UniversityId <= 0)
                    throw new TenantViolationException($"{name} needs an institution when created in an elevated scope");
                continue;
            }

            var current = tenant.UniversityId
                ?? throw new TenantViolationException($"{name} cannot be saved: no institution is in effect");

            if (entry.State == EntityState.Added)
            {
                if (entry.Entity.UniversityId <= 0)
                    entry.Entity.UniversityId = current;
                else if (entry.Entity.UniversityId != current)
                    throw new TenantViolationException($"{name} cannot be created for another institution");
                continue;
            }

            if (universityProperty.OriginalValue != current)
                throw new TenantViolationException($"{name} belongs to another institution");
        }
    }
}
