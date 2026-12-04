using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Infrastructure.Repositories;

public class GradingLimitRepository : IGradingLimitRepository
{
    private readonly TutoriaDbContext _context;

    public GradingLimitRepository(TutoriaDbContext context)
    {
        _context = context;
    }

    public async Task<List<string>> GetSeenHashesAsync(int courseId, int externalQuizId, IReadOnlyCollection<string> hashes)
        => await _context.GradingAnswerFingerprints
            .Where(f => f.CourseId == courseId && f.ExternalQuizId == externalQuizId && hashes.Contains(f.Hash))
            .Select(f => f.Hash)
            .ToListAsync();

    public async Task AddFingerprintsAsync(int courseId, int externalQuizId, IEnumerable<string> hashes)
    {
        var now = DateTime.UtcNow;
        foreach (var h in hashes.Distinct())
        {
            _context.GradingAnswerFingerprints.Add(new GradingAnswerFingerprint
            {
                CourseId = courseId, ExternalQuizId = externalQuizId, Hash = h, CreatedAt = now,
            });
        }
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Two jobs for the same quiz at once: the unique index already holds some of these.
            _context.ChangeTracker.Clear();
        }
    }

    public async Task<int> CountFingerprintsAsync(int courseId, int externalQuizId)
        => await _context.GradingAnswerFingerprints.CountAsync(f => f.CourseId == courseId && f.ExternalQuizId == externalQuizId);

    public async Task<List<GradingJobStamp>> GetQuizJobsAsync(int courseId, int externalQuizId)
        => await _context.GradingJobs
            .Where(j => j.CourseId == courseId && j.ExternalQuizId == externalQuizId && j.Status != "failed")
            .Select(j => new GradingJobStamp(j.CreatedAt, j.CountsTowardLimit))
            .ToListAsync();

    public async Task<int?> GetCourseIdAsync(int universityId, int externalCourseId)
        => await _context.Courses
            .Where(c => c.UniversityId == universityId && c.ExternalCourseId == externalCourseId)
            .Select(c => (int?)c.Id)
            .FirstOrDefaultAsync();

    public async Task<List<GradingQuizRef>> GetUniversityQuizzesAsync(int universityId)
        => await _context.GradingJobs
            .Where(j => j.ExternalQuizId != null && j.Course.UniversityId == universityId)
            .Select(j => new GradingQuizRef(j.CourseId, j.Course.ExternalCourseId, j.Course.Name, j.ExternalQuizId!.Value))
            .Distinct()
            .ToListAsync();

    public async Task<int> SumExtrasAsync(int universityId, int externalCourseId, int externalQuizId)
        => await _context.GradingExtraAllowances
            .Where(e => e.UniversityId == universityId && e.ExternalCourseId == externalCourseId && e.ExternalQuizId == externalQuizId)
            .SumAsync(e => (int?)e.ExtraReanalyses) ?? 0;

    public async Task<List<GradingExtraAllowance>> GetExtrasAsync(int universityId)
        => await _context.GradingExtraAllowances
            .Where(e => e.UniversityId == universityId)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync();

    public async Task<GradingExtraAllowance> AddExtraAsync(GradingExtraAllowance extra)
    {
        _context.GradingExtraAllowances.Add(extra);
        await _context.SaveChangesAsync();
        return extra;
    }

    public async Task<bool> DeleteExtraAsync(int universityId, int extraId)
    {
        var row = await _context.GradingExtraAllowances.FirstOrDefaultAsync(e => e.Id == extraId && e.UniversityId == universityId);
        if (row == null)
            return false;
        _context.GradingExtraAllowances.Remove(row);
        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<int> SetLimitsAsync(int universityId, int daily, int total)
        => await _context.Universities.Where(u => u.Id == universityId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.GradingDailyReanalysisLimit, daily)
                .SetProperty(u => u.GradingTotalReanalysisLimit, total));
}
