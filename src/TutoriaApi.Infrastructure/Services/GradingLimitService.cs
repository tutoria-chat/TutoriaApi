using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;

namespace TutoriaApi.Infrastructure.Services;

/// <summary>
/// Limits on re-analysing the same quiz with AI (cost control).
///
/// Every answer sent for a quiz is fingerprinted (SHA-256 of attempt id, slot and answer
/// text; the answer itself is not stored). A job that re-sends any answer seen before is a
/// re-analysis and counts against the institution's limits: per quiz, at most
/// GradingDailyReanalysisLimit in a rolling 24 hours and GradingTotalReanalysisLimit in
/// total plus the extras Tutoria staff granted (and charged) for that quiz. First analyses
/// and jobs that only carry new answers (students who submitted later) are free.
/// Limits are never unlimited: the minimum is 1.
/// </summary>
public class GradingLimitService : IGradingLimitService
{
    public const int MinLimit = 1;
    public const int MaxDailyLimit = 50;
    public const int MaxTotalLimit = 500;

    private readonly IGradingLimitRepository _repo;
    private readonly IUniversityRepository _universities;

    public GradingLimitService(IGradingLimitRepository repo, IUniversityRepository universities)
    {
        _repo = repo;
        _universities = universities;
    }

    public async Task<GradingRunCheck> CheckAsync(University university, int courseId, int externalCourseId, byte[] payload)
    {
        var (quizId, hashes) = Fingerprint(payload);
        if (quizId == null || hashes.Count == 0)
            return new GradingRunCheck(quizId, false, hashes.Count, 0, hashes);

        var seen = await _repo.GetSeenHashesAsync(courseId, quizId.Value, hashes);
        var seenSet = seen.ToHashSet();
        var fresh = hashes.Where(h => !seenSet.Contains(h)).ToList();
        var isReanalysis = seenSet.Count > 0;

        if (isReanalysis)
        {
            var usage = await UsageAsync(university, courseId, externalCourseId, quizId.Value, null);
            if (usage.ReanalysesToday >= usage.DailyLimit)
            {
                var when = usage.NextDailySlotAt.HasValue
                    ? $" Tente de novo depois de {ToBrasilia(usage.NextDailySlotAt.Value):dd/MM 'às' HH:mm}"
                    : "";
                throw new GradingLimitExceededException(
                    $"Limite diário atingido: este questionário já foi reanalisado {usage.ReanalysesToday} " +
                    $"vez(es) nas últimas 24 horas (limite {usage.DailyLimit}).{when}. " +
                    "Analisar só as respostas novas continua liberado.");
            }
            if (usage.ReanalysesTotal >= usage.TotalLimit)
            {
                throw new GradingLimitExceededException(
                    $"Este questionário já usou as {usage.TotalLimit} reanálises disponíveis. " +
                    "Para liberar mais, fale com a Tutoria. Analisar só as respostas novas continua liberado.");
            }
        }

        return new GradingRunCheck(quizId, isReanalysis, fresh.Count, seenSet.Count, fresh);
    }

    public async Task RecordAsync(int courseId, GradingRunCheck check)
    {
        if (check.ExternalQuizId == null || check.NewHashes.Count == 0)
            return;
        await _repo.AddFingerprintsAsync(courseId, check.ExternalQuizId.Value, check.NewHashes);
    }

    public async Task<GradingQuizUsage> GetQuizUsageAsync(int universityId, int externalCourseId, int externalQuizId)
    {
        var university = await _universities.GetByIdAsync(universityId)
            ?? throw new KeyNotFoundException("University not found");
        var courseId = await _repo.GetCourseIdAsync(university.Id, externalCourseId);
        return await UsageAsync(university, courseId, externalCourseId, externalQuizId, null);
    }

    public async Task<GradingLimitsOverview> GetOverviewAsync(int universityId)
    {
        var university = await _universities.GetByIdAsync(universityId)
            ?? throw new KeyNotFoundException("University not found");
        var rows = await _repo.GetUniversityQuizzesAsync(university.Id);
        var list = new List<GradingQuizUsage>();
        foreach (var r in rows.Where(r => r.ExternalCourseId != null))
        {
            list.Add(await UsageAsync(university, r.CourseId, r.ExternalCourseId!.Value, r.ExternalQuizId, r.CourseName));
        }
        return new GradingLimitsOverview(
            Math.Max(MinLimit, university.GradingDailyReanalysisLimit),
            Math.Max(MinLimit, university.GradingTotalReanalysisLimit),
            list.OrderByDescending(u => u.LastRunAt).ToList(),
            await _repo.GetExtrasAsync(universityId));
    }

    public async Task<IReadOnlyList<GradingExtraAllowance>> GetExtrasAsync(int universityId)
        => await _repo.GetExtrasAsync(universityId);

    public async Task<GradingExtraAllowance> GrantExtraAsync(int universityId, int externalCourseId, int externalQuizId,
        int extra, decimal priceBRL, string? note, int grantedByUserId)
    {
        if (extra < 1 || extra > MaxTotalLimit)
            throw new ArgumentException($"Extra re-analyses must be between 1 and {MaxTotalLimit}");
        if (priceBRL < 0)
            throw new ArgumentException("Price cannot be negative");
        var row = new GradingExtraAllowance
        {
            UniversityId = universityId,
            ExternalCourseId = externalCourseId,
            ExternalQuizId = externalQuizId,
            ExtraReanalyses = extra,
            PriceBRL = priceBRL,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            GrantedByUserId = grantedByUserId,
        };
        return await _repo.AddExtraAsync(row);
    }

    public Task<bool> DeleteExtraAsync(int universityId, int extraId)
        => _repo.DeleteExtraAsync(universityId, extraId);

    public async Task SetLimitsAsync(int universityId, int daily, int total)
    {
        if (daily < MinLimit || daily > MaxDailyLimit)
            throw new ArgumentException($"Daily limit must be between {MinLimit} and {MaxDailyLimit}");
        if (total < MinLimit || total > MaxTotalLimit)
            throw new ArgumentException($"Total limit must be between {MinLimit} and {MaxTotalLimit}");
        var rows = await _repo.SetLimitsAsync(universityId, daily, total);
        if (rows == 0)
            throw new KeyNotFoundException("University not found");
    }

    private async Task<GradingQuizUsage> UsageAsync(University university, int? courseId, int externalCourseId,
        int quizId, string? courseName)
    {
        var since = DateTime.UtcNow.AddHours(-24);
        var jobs = courseId == null
            ? new List<GradingJobStamp>()
            : await _repo.GetQuizJobsAsync(courseId.Value, quizId);
        var counted = jobs.Where(j => j.CountsTowardLimit).ToList();
        var today = counted.Where(j => j.CreatedAt >= since).OrderBy(j => j.CreatedAt).ToList();
        var extras = await _repo.SumExtrasAsync(university.Id, externalCourseId, quizId);
        var answers = courseId == null ? 0 : await _repo.CountFingerprintsAsync(courseId.Value, quizId);
        var daily = Math.Max(MinLimit, university.GradingDailyReanalysisLimit);
        var total = Math.Max(MinLimit, university.GradingTotalReanalysisLimit) + extras;
        DateTime? next = today.Count >= daily && today.Count > 0 ? today[today.Count - daily].CreatedAt?.AddHours(24) : null;
        return new GradingQuizUsage(externalCourseId, quizId, courseName, jobs.Count, today.Count, counted.Count,
            daily, total, extras, answers, jobs.Max(j => j.CreatedAt), next);
    }

    private static DateTime ToBrasilia(DateTime utc)
    {
        try
        {
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc),
                TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"));
        }
        catch (TimeZoneNotFoundException)
        {
            return utc.AddHours(-3);
        }
    }

    /// <summary>Quiz id and one fingerprint per answer in the plugin payload
    /// ([{quiz_cmid, questions:[{attemptid, slot, answer, quiz_cmid}]}]).</summary>
    public static (int? QuizId, List<string> Hashes) Fingerprint(byte[] payload)
    {
        int? quiz = null;
        var hashes = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return (null, hashes);
            foreach (var s in doc.RootElement.EnumerateArray())
            {
                if (s.ValueKind != JsonValueKind.Object)
                    continue;
                quiz ??= Int(s, "quiz_cmid");
                if (!s.TryGetProperty("questions", out var qs) || qs.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var q in qs.EnumerateArray())
                {
                    if (q.ValueKind != JsonValueKind.Object)
                        continue;
                    quiz ??= Int(q, "quiz_cmid");
                    var attempt = Int(q, "attemptid");
                    var slot = Int(q, "slot");
                    if (attempt == null || slot == null)
                        continue;
                    var answer = q.TryGetProperty("answer", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() ?? "" : "";
                    var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{attempt}|{slot}|{answer}"));
                    hashes.Add(Convert.ToHexString(bytes).ToLowerInvariant());
                }
            }
        }
        catch (JsonException)
        {
            return (null, new List<string>());
        }
        return (quiz, hashes);
    }

    private static int? Int(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v))
            return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i))
            return i;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var j))
            return j;
        return null;
    }
}
