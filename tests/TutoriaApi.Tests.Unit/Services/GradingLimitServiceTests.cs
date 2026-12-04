using System.Text;
using Moq;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Infrastructure.Services;
using Xunit;

namespace TutoriaApi.Tests.Unit.Services;

public class GradingLimitServiceTests
{
    private readonly Mock<IGradingLimitRepository> _repo = new();
    private readonly Mock<IUniversityRepository> _universities = new();
    private readonly GradingLimitService _service;
    private readonly University _uni = new()
    {
        Id = 1, Name = "U", Code = "U", GradingDailyReanalysisLimit = 3, GradingTotalReanalysisLimit = 10,
    };

    public GradingLimitServiceTests()
    {
        _service = new GradingLimitService(_repo.Object, _universities.Object);
        _universities.Setup(r => r.GetByIdAsync(1)).ReturnsAsync(_uni);
        _repo.Setup(r => r.GetQuizJobsAsync(It.IsAny<int>(), It.IsAny<int>())).ReturnsAsync(new List<GradingJobStamp>());
        _repo.Setup(r => r.SumExtrasAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>())).ReturnsAsync(0);
    }

    private static byte[] Payload(params (int attempt, int slot, string answer)[] answers)
    {
        var qs = string.Join(",", answers.Select(a =>
            $"{{\"attemptid\":{a.attempt},\"slot\":{a.slot},\"answer\":\"{a.answer}\",\"quiz_cmid\":77}}"));
        return Encoding.UTF8.GetBytes($"[{{\"quiz_cmid\":77,\"questions\":[{qs}]}}]");
    }

    private void Seen(params string[] hashes)
        => _repo.Setup(r => r.GetSeenHashesAsync(5, 77, It.IsAny<IReadOnlyCollection<string>>()))
            .ReturnsAsync(hashes.ToList());

    private void Jobs(int recent, int older)
    {
        var now = DateTime.UtcNow;
        var list = Enumerable.Range(0, recent).Select(i => new GradingJobStamp(now.AddHours(-1 - i), true))
            .Concat(Enumerable.Range(0, older).Select(i => new GradingJobStamp(now.AddDays(-3 - i), true)))
            .ToList();
        _repo.Setup(r => r.GetQuizJobsAsync(5, 77)).ReturnsAsync(list);
    }

    [Fact]
    public void Fingerprint_ReadsQuizAndHashesEachAnswer()
    {
        var (quiz, hashes) = GradingLimitService.Fingerprint(Payload((10, 1, "a"), (10, 2, "b")));
        Assert.Equal(77, quiz);
        Assert.Equal(2, hashes.Count);
        Assert.NotEqual(hashes[0], hashes[1]);
        Assert.Equal(64, hashes[0].Length);
    }

    [Fact]
    public void Fingerprint_InvalidJson_ReturnsNothing()
    {
        var (quiz, hashes) = GradingLimitService.Fingerprint(Encoding.UTF8.GetBytes("not json"));
        Assert.Null(quiz);
        Assert.Empty(hashes);
    }

    [Fact]
    public async Task CheckAsync_FirstAnalysis_IsFreeEvenAtTheLimit()
    {
        Seen();
        Jobs(recent: 3, older: 7);
        var check = await _service.CheckAsync(_uni, 5, 9, Payload((10, 1, "a")));
        Assert.False(check.IsReanalysis);
        Assert.Equal(1, check.NewAnswers);
    }

    [Fact]
    public async Task CheckAsync_Reanalysis_UnderLimits_Counts()
    {
        var (_, hashes) = GradingLimitService.Fingerprint(Payload((10, 1, "a")));
        Seen(hashes[0]);
        Jobs(recent: 2, older: 3);
        var check = await _service.CheckAsync(_uni, 5, 9, Payload((10, 1, "a"), (11, 1, "new")));
        Assert.True(check.IsReanalysis);
        Assert.Equal(1, check.NewAnswers);
        Assert.Equal(1, check.RepeatedAnswers);
        Assert.Single(check.NewHashes);
    }

    [Fact]
    public async Task CheckAsync_Reanalysis_DailyLimitReached_Throws()
    {
        var (_, hashes) = GradingLimitService.Fingerprint(Payload((10, 1, "a")));
        Seen(hashes[0]);
        Jobs(recent: 3, older: 0);
        var ex = await Assert.ThrowsAsync<GradingLimitExceededException>(
            () => _service.CheckAsync(_uni, 5, 9, Payload((10, 1, "a"))));
        Assert.Contains("24 horas", ex.Message);
    }

    [Fact]
    public async Task CheckAsync_Reanalysis_TotalLimitReached_Throws()
    {
        var (_, hashes) = GradingLimitService.Fingerprint(Payload((10, 1, "a")));
        Seen(hashes[0]);
        Jobs(recent: 0, older: 10);
        var ex = await Assert.ThrowsAsync<GradingLimitExceededException>(
            () => _service.CheckAsync(_uni, 5, 9, Payload((10, 1, "a"))));
        Assert.Contains("fale com a Tutoria", ex.Message);
    }

    [Fact]
    public async Task CheckAsync_PaidExtrasRaiseTheTotal()
    {
        var (_, hashes) = GradingLimitService.Fingerprint(Payload((10, 1, "a")));
        Seen(hashes[0]);
        Jobs(recent: 0, older: 10);
        _repo.Setup(r => r.SumExtrasAsync(1, 9, 77)).ReturnsAsync(5);
        var check = await _service.CheckAsync(_uni, 5, 9, Payload((10, 1, "a")));
        Assert.True(check.IsReanalysis);
    }

    [Fact]
    public async Task CheckAsync_ZeroLimitInData_IsTreatedAsOne()
    {
        _uni.GradingDailyReanalysisLimit = 0;
        var (_, hashes) = GradingLimitService.Fingerprint(Payload((10, 1, "a")));
        Seen(hashes[0]);
        Jobs(recent: 1, older: 0);
        await Assert.ThrowsAsync<GradingLimitExceededException>(
            () => _service.CheckAsync(_uni, 5, 9, Payload((10, 1, "a"))));
    }

    [Fact]
    public async Task RecordAsync_StoresOnlyNewHashes()
    {
        var check = new GradingRunCheck(77, true, 1, 1, new List<string> { "h1" });
        await _service.RecordAsync(5, check);
        _repo.Verify(r => r.AddFingerprintsAsync(5, 77, It.Is<IEnumerable<string>>(h => h.Single() == "h1")), Times.Once);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(3, 0)]
    [InlineData(51, 10)]
    [InlineData(3, 501)]
    public async Task SetLimitsAsync_OutOfRange_Throws(int daily, int total)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.SetLimitsAsync(1, daily, total));
    }

    [Fact]
    public async Task SetLimitsAsync_UnknownUniversity_Throws()
    {
        _repo.Setup(r => r.SetLimitsAsync(99, 3, 10)).ReturnsAsync(0);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.SetLimitsAsync(99, 3, 10));
    }

    [Fact]
    public async Task GrantExtraAsync_NegativePrice_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.GrantExtraAsync(1, 9, 77, 5, -1m, null, 2));
    }

    [Fact]
    public async Task GrantExtraAsync_Valid_SavesRecord()
    {
        _repo.Setup(r => r.AddExtraAsync(It.IsAny<GradingExtraAllowance>())).ReturnsAsync((GradingExtraAllowance e) => e);
        var row = await _service.GrantExtraAsync(1, 9, 77, 5, 150m, "  pedido do cliente ", 2);
        Assert.Equal(5, row.ExtraReanalyses);
        Assert.Equal(150m, row.PriceBRL);
        Assert.Equal("pedido do cliente", row.Note);
    }

    [Fact]
    public async Task GetQuizUsageAsync_UnknownUniversity_Throws()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.GetQuizUsageAsync(99, 9, 77));
    }
}
