using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Infrastructure.Repositories;

public class UsageRepository : IUsageRepository
{
    private const string BillingPermission = "subscription:manage";
    private readonly TutoriaDbContext _context;

    public UsageRepository(TutoriaDbContext context)
    {
        _context = context;
    }

    public async Task<int> CountChatStudentsAsync(int universityId, DateOnly month)
        => await _context.StudentMonthlyChatUsages
            .CountAsync(u => u.UniversityId == universityId && u.Month == month && u.Messages > 0);

    public async Task<int> SumChatMessagesAsync(int universityId, DateOnly month)
        => await _context.StudentMonthlyChatUsages
            .Where(u => u.UniversityId == universityId && u.Month == month)
            .SumAsync(u => u.Messages);

    public async Task<List<StudentAtLimit>> GetStudentsAtLimitAsync(int universityId, DateOnly month, int limit)
    {
        var rows = await _context.StudentMonthlyChatUsages
            .Where(u => u.UniversityId == universityId && u.Month == month && u.Messages >= limit)
            .Join(_context.Users, u => u.UserId, s => s.UserId, (u, s) => new { u.UserId, s.FirstName, s.LastName, u.Messages })
            .OrderBy(r => r.FirstName).ThenBy(r => r.LastName)
            .ToListAsync();
        return rows.Select(r => new StudentAtLimit(r.UserId, $"{r.FirstName} {r.LastName}".Trim(), r.Messages)).ToList();
    }

    public async Task<int> CountUnitsSinceAsync(int contractId, DateTime sinceUtc)
        => await _context.CorrectionLedgers
            .Where(l => l.ContractId == contractId && l.UnitsConsumed > 0 && l.FirstAnalysedAt >= sinceUtc)
            .SumAsync(l => l.UnitsConsumed);

    public async Task<List<UsageRecipient>> GetBillingRecipientsAsync(int universityId)
    {
        var permissionId = await _context.Permissions
            .Where(p => p.Code == BillingPermission).Select(p => (int?)p.Id).FirstOrDefaultAsync();
        if (permissionId == null)
            return new List<UsageRecipient>();
        var roles = _context.RolePermissions.Where(rp => rp.PermissionId == permissionId).Select(rp => rp.Role);
        var extra = _context.UserPermissions.Where(up => up.PermissionId == permissionId).Select(up => up.UserId);
        var members = _context.UserUniversities.Where(m => m.UniversityId == universityId).Select(m => m.UserId);

        var users = await _context.Users
            .Where(u => u.IsActive
                && u.UserType != UserTypes.Student && u.UserType != UserTypes.SuperAdmin
                && (u.UniversityId == universityId || members.Contains(u.UserId))
                && (roles.Contains(u.UserType) || extra.Contains(u.UserId)))
            .Select(u => new { u.UserId, u.Email, u.FirstName, u.LastName, u.LanguagePreference })
            .ToListAsync();
        return users
            .Where(u => !string.IsNullOrWhiteSpace(u.Email))
            .GroupBy(u => u.Email.Trim().ToLowerInvariant())
            .Select(g => g.First())
            .Select(u => new UsageRecipient(u.UserId, u.Email.Trim(), $"{u.FirstName} {u.LastName}".Trim(),
                string.IsNullOrWhiteSpace(u.LanguagePreference) ? "pt-br" : u.LanguagePreference))
            .ToList();
    }

    public async Task<List<UsageAlertNotification>> GetAlertsAsync(int contractId)
        => await _context.UsageAlertNotifications.Where(a => a.ContractId == contractId).ToListAsync();

    public async Task AddAlertAsync(UsageAlertNotification alert)
    {
        _context.UsageAlertNotifications.Add(alert);
        await _context.SaveChangesAsync();
    }

    public async Task RemoveAlertsAsync(IReadOnlyCollection<UsageAlertNotification> alerts)
    {
        if (alerts.Count == 0) return;
        _context.UsageAlertNotifications.RemoveRange(alerts);
        await _context.SaveChangesAsync();
    }

    public async Task<List<UniversityContract>> GetActiveContractsAsync()
        => await _context.UniversityContracts
            .Include(c => c.TopUps)
            .Where(c => c.Status == ContractStatuses.Active)
            .ToListAsync();

    public async Task<string?> GetUniversityNameAsync(int universityId)
        => await _context.Universities.Where(u => u.Id == universityId).Select(u => u.Name).FirstOrDefaultAsync();
}
