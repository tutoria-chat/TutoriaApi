namespace TutoriaApi.Core.Interfaces;

/// <summary>
/// An entity that belongs to exactly one institution.
/// Every entity that implements this gets, automatically:
/// a query filter (rows of other institutions are invisible) and a write guard
/// (rows cannot be created in, moved to or changed for another institution).
/// New entities with a <c>UniversityId</c> must implement it (enforced by a unit test).
/// </summary>
public interface ITenantScoped
{
    int UniversityId { get; set; }
}
