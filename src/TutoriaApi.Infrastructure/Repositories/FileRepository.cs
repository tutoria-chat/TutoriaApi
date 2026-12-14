using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;
using FileEntity = TutoriaApi.Core.Entities.File;

namespace TutoriaApi.Infrastructure.Repositories;

public class FileRepository : Repository<FileEntity>, IFileRepository
{
    public FileRepository(TutoriaDbContext context) : base(context)
    {
    }

    public async Task<FileEntity?> GetWithModuleAsync(int id)
    {
        return await _dbSet
            .Include(f => f.Module)
                .ThenInclude(m => m.Course)
                    .ThenInclude(c => c.University)
            .FirstOrDefaultAsync(f => f.Id == id);
    }

    public async Task<(IEnumerable<FileEntity> Items, int Total)> SearchAsync(
        int? moduleId,
        string? search,
        int page,
        int pageSize,
        List<int>? allowedModuleIds = null)
    {
        var query = _dbSet
            .Include(f => f.Module)
                .ThenInclude(m => m.Course)
            .AsQueryable();

        // Access control filter (exclude professor agent files which have no module).
        // An empty list MUST still apply so a user with no allowed modules sees zero
        // files rather than every file in the system.
        if (allowedModuleIds != null)
        {
            query = query.Where(f => f.ModuleId.HasValue && allowedModuleIds.Contains(f.ModuleId.Value));
        }

        if (moduleId.HasValue)
        {
            query = query.Where(f => f.ModuleId == moduleId.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = SearchPattern.Contains(search);
            query = query.Where(f => EF.Functions.ILike(f.FileName, pattern));
        }

        var total = await query.CountAsync();
        var items = await query
            .OrderBy(f => f.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, total);
    }

    public async Task<List<FileEntity>> GetByModuleIdAsync(int moduleId)
    {
        return await _dbSet
            .Where(f => f.ModuleId == moduleId)
            .ToListAsync();
    }

    public async Task<int?> GetProfessorAgentUniversityIdAsync(int professorAgentId)
    {
        return await _context.ProfessorAgents
            .Where(a => a.Id == professorAgentId)
            .Select(a => (int?)a.UniversityId)
            .FirstOrDefaultAsync();
    }

    public async Task<List<FileEntity>> GetByProfessorAgentIdAsync(int professorAgentId)
    {
        return await _dbSet
            .Where(f => f.ProfessorAgentId == professorAgentId && f.IsActive)
            .OrderByDescending(f => f.CreatedAt)
            .ToListAsync();
    }

    public async Task<bool> ExistsByBlobNameAsync(string blobName)
    {
        return await _dbSet.AnyAsync(f => f.BlobPath == blobName);
    }

    public async Task<List<FileEntity>> GetFailedYoutubeTranscriptionsFromLast72HoursAsync()
    {
        var cutoffDate = DateTime.UtcNow.AddHours(-72);

        return await _dbSet
            .Where(f => f.SourceType == "youtube"
                     && f.TranscriptionStatus == "failed"
                     && f.CreatedAt >= cutoffDate
                     && f.IsActive)
            .Include(f => f.Module)
            .OrderBy(f => f.CreatedAt)
            .ToListAsync();
    }

    public async Task<List<FileEntity>> GetCompletedTranscriptionsAsync(
        List<int> moduleIds,
        DateTime? startDate = null,
        DateTime? endDate = null)
    {
        var query = _dbSet
            .Where(f => f.ModuleId.HasValue && moduleIds.Contains(f.ModuleId.Value)
                     && f.SourceType == "youtube"
                     && f.TranscriptionStatus == "completed"
                     && f.TranscriptionCostUSD != null
                     && f.IsActive);

        if (startDate.HasValue)
        {
            query = query.Where(f => f.TranscriptedAt >= startDate.Value);
        }

        if (endDate.HasValue)
        {
            var endDateTime = endDate.Value.Date.AddDays(1).AddTicks(-1);
            query = query.Where(f => f.TranscriptedAt <= endDateTime);
        }

        return await query.ToListAsync();
    }
}
