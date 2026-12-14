using Microsoft.EntityFrameworkCore;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Data;

namespace TutoriaApi.Infrastructure.Repositories;

public class UniversityRepository : Repository<University>, IUniversityRepository
{
    public UniversityRepository(TutoriaDbContext context) : base(context)
    {
    }

    public async Task<University?> GetByNameAsync(string name)
    {
        return await _dbSet.FirstOrDefaultAsync(u => u.Name == name);
    }

    public async Task<List<string>> GetAllAllowedOriginsAsync()
    {
        return await _dbSet
            .Where(u => u.AllowedOrigins != null && u.AllowedOrigins != "")
            .Select(u => u.AllowedOrigins!)
            .ToListAsync();
    }

    public async Task<University?> GetByCodeAsync(string code)
    {
        return await _dbSet.FirstOrDefaultAsync(u => u.Code == code);
    }

    public async Task<University?> GetByIdWithCoursesAsync(int id)
    {
        return await _dbSet
            .Include(u => u.Courses)
            .FirstOrDefaultAsync(u => u.Id == id);
    }

    public async Task<List<University>> GetByIdsAsync(List<int> ids)
    {
        return await _dbSet
            .Where(u => ids.Contains(u.Id))
            .ToListAsync();
    }

    public async Task<bool> ExistsByNameAsync(string name)
    {
        return await _dbSet.AnyAsync(u => u.Name == name);
    }

    public async Task<bool> ExistsByCodeAsync(string code)
    {
        return await _dbSet.AnyAsync(u => u.Code == code);
    }

    public async Task<(IEnumerable<University> Items, int Total)> SearchAsync(string? search, int page, int pageSize)
    {
        var query = _dbSet.Include(u => u.Personalization).AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = SearchPattern.Contains(search);
            query = query.Where(u => EF.Functions.ILike(u.Name, pattern) || EF.Functions.ILike(u.Code, pattern));
        }

        var total = await query.CountAsync();
        var items = await query
            .OrderBy(u => u.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, total);
    }

    public async Task<int> GetProfessorsCountAsync(int universityId)
    {
        return await _context.Users
            .Where(u => u.UserType == "professor" && u.UniversityId == universityId)
            .CountAsync();
    }

    public async Task<int> GetModulesCountByCourseAsync(int courseId)
    {
        return await _context.Modules
            .Where(m => m.CourseId == courseId)
            .CountAsync();
    }

    public async Task<int> GetAssignedProfessorsCountByCourseAsync(int courseId)
    {
        return await _context.ProfessorCourses
            .Where(pc => pc.CourseId == courseId)
            .CountAsync();
    }

    public async Task<int> GetStudentsCountByCourseAsync(int courseId)
    {
        return await _context.StudentCourses
            .Where(sc => sc.CourseId == courseId)
            .CountAsync();
    }

    public async Task<int> SetHasAssignmentsAsync(int id, bool hasAssignments)
    {
        return await _context.Universities
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.HasAssignments, hasAssignments));
    }

    public async Task<int> SetHasAIQuizzesAsync(int id, bool hasAIQuizzes)
    {
        return await _context.Universities
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.HasAIQuizzes, hasAIQuizzes));
    }

    public async Task<int> SetHasExamsAsync(int id, bool hasExams)
    {
        return await _context.Universities
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.HasExams, hasExams));
    }

    public async Task<int> SetAllowProfessorCourseCreationAsync(int id, bool allow)
    {
        return await _context.Universities
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.AllowProfessorCourseCreation, allow));
    }

    public async Task<int> SetHasTutorChatAsync(int id, bool hasTutorChat, int dailyChatMessageLimit)
    {
        return await _context.Universities
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.HasTutorChat, hasTutorChat)
                .SetProperty(u => u.DailyChatMessageLimit, dailyChatMessageLimit));
    }

    public async Task<int> SetScoreAttestationAsync(int id, string attestationJson, int attestedByUserId, DateTime attestedAt)
        => await _context.Universities
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.ScoreAttestationJson, attestationJson)
                .SetProperty(u => u.ScoreAttestedByUserId, attestedByUserId)
                .SetProperty(u => u.ScoreAttestedAt, attestedAt));

    public async Task<int> SetGradingModeAsync(int id, string institutionType, string gradingMode,
        string? contractRef, int changedByUserId, DateTime changedAt)
    {
        return await _context.Universities
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.InstitutionType, institutionType)
                .SetProperty(u => u.GradingMode, gradingMode)
                .SetProperty(u => u.GradingModeContractRef, contractRef)
                .SetProperty(u => u.GradingModeChangedByUserId, changedByUserId)
                .SetProperty(u => u.GradingModeChangedAt, changedAt));
    }
}
