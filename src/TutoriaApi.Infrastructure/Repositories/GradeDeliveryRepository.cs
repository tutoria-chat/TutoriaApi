using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Infrastructure.Repositories;

public class GradeDeliveryRepository : IGradeDeliveryRepository
{
    private readonly TutoriaDbContext _context;

    public GradeDeliveryRepository(TutoriaDbContext context) => _context = context;

    public async Task AddRangeAsync(IEnumerable<ExamGradeDelivery> deliveries)
    {
        _context.ExamGradeDeliveries.AddRange(deliveries);
        await _context.SaveChangesAsync();
    }

    public Task<bool> HasPendingAsync(int examId, int studentId, string channel, int? mappingId)
        => _context.ExamGradeDeliveries.AnyAsync(d => d.ExamId == examId && d.StudentId == studentId
            && d.Channel == channel && d.LtiContextMappingId == mappingId && d.Status == GradeDeliveryRules.StatusPending);

    public Task<List<ExamGradeDelivery>> GetDueAsync(DateTime now, int limit)
        => _context.ExamGradeDeliveries
            .Where(d => d.Status == GradeDeliveryRules.StatusPending && d.NextAttemptAt <= now)
            .OrderBy(d => d.NextAttemptAt).ThenBy(d => d.Id)
            .Take(limit)
            .ToListAsync();

    public async Task<bool> TryClaimAsync(long id, DateTime now, DateTime claimUntil)
        => await _context.ExamGradeDeliveries
            .Where(d => d.Id == id && d.Status == GradeDeliveryRules.StatusPending && d.NextAttemptAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.NextAttemptAt, claimUntil)) == 1;

    public Task<List<ExamGradeDelivery>> GetByExamAsync(int examId, int limit)
        => _context.ExamGradeDeliveries.AsNoTracking()
            .Where(d => d.ExamId == examId)
            .OrderByDescending(d => d.Id)
            .Take(limit)
            .ToListAsync();

    public Task<int> ResetFailedAsync(int examId, DateTime now)
        => _context.ExamGradeDeliveries
            .Where(d => d.ExamId == examId && d.Status == GradeDeliveryRules.StatusFailed)
            .ExecuteUpdateAsync(s => s
                .SetProperty(d => d.Status, GradeDeliveryRules.StatusPending)
                .SetProperty(d => d.AttemptCount, 0)
                .SetProperty(d => d.NextAttemptAt, now)
                .SetProperty(d => d.UpdatedAt, now));

    public Task SaveChangesAsync() => _context.SaveChangesAsync();
}
