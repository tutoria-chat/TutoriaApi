using TutoriaApi.Core.Entities;

namespace TutoriaApi.Core.Interfaces;

/// <summary>A student who hit the monthly message limit.</summary>
public record StudentAtLimit(int UserId, string Name, int Messages);

/// <summary>Someone who receives a university's usage alerts.</summary>
public record UsageRecipient(int UserId, string Email, string Name, string Language);

/// <summary>Data access for usage cards and alerts (pricing v3). Callers set the tenant scope.</summary>
public interface IUsageRepository
{
    /// <summary>Distinct students with at least one counted message in the month.</summary>
    Task<int> CountChatStudentsAsync(int universityId, DateOnly month);

    Task<int> SumChatMessagesAsync(int universityId, DateOnly month);

    Task<List<StudentAtLimit>> GetStudentsAtLimitAsync(int universityId, DateOnly month, int limit);

    /// <summary>Corrections (units) a contract took since a moment (for the projection).</summary>
    Task<int> CountUnitsSinceAsync(int contractId, DateTime sinceUtc);

    /// <summary>Active staff of the university whose role or extra permissions include subscription:manage.</summary>
    Task<List<UsageRecipient>> GetBillingRecipientsAsync(int universityId);

    Task<List<UsageAlertNotification>> GetAlertsAsync(int contractId);

    Task AddAlertAsync(UsageAlertNotification alert);

    Task RemoveAlertsAsync(IReadOnlyCollection<UsageAlertNotification> alerts);

    /// <summary>Active contracts of every university (the caller elevates).</summary>
    Task<List<UniversityContract>> GetActiveContractsAsync();

    Task<string?> GetUniversityNameAsync(int universityId);
}
