namespace TutoriaApi.Core.Interfaces;

/// <summary>
/// The institution the current unit of work acts for. Scoped: one per HTTP request or background job.
/// Deny by default: with no institution resolved and no elevation, tenant-scoped entities return no
/// rows and cannot be written.
/// </summary>
public interface ITenantContext
{
    /// <summary>Institution in effect, or null when none is resolved (or while elevated).</summary>
    int? UniversityId { get; }

    /// <summary>True inside an <see cref="Elevate"/> scope: tenant filtering and guarding are off.</summary>
    bool IsElevated { get; }

    /// <summary>True when an institution is in effect or the scope is elevated.</summary>
    bool IsResolved { get; }

    /// <summary>
    /// Acts for one institution until disposed. For background jobs, API-key endpoints and super
    /// admins working on a specific institution. A signed-in staff member of another institution
    /// cannot do this.
    /// </summary>
    IDisposable Use(int universityId);

    /// <summary>
    /// Turns tenant filtering off until disposed, for work that is cross-institution by nature
    /// (platform reports, maintenance jobs). Only super admins and code without a signed-in user
    /// may elevate; the reason is logged.
    /// </summary>
    IDisposable Elevate(string reason);
}
