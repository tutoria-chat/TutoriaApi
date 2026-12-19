using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Core.Entities;

/// <summary>
/// One usage alert e-mail batch of a contract (pricing v3). The unique (ContractId, Key) index makes the alert
/// jobs idempotent: "corrections:70", "corrections:90", "corrections:0", "overuse:2027-03", "pool:2027-03:90",
/// "monthly:2027-03". Correction thresholds are re-armed (row removed) when a top-up brings usage back below them.
/// </summary>
public class UsageAlertNotification : ITenantScoped
{
    public long Id { get; set; }
    public int UniversityId { get; set; }
    public int ContractId { get; set; }
    public required string Key { get; set; }
    public DateTime SentAt { get; set; }
    public int RecipientsCount { get; set; }
}
