using System.Text;
using System.Text.Json.Nodes;
using TutoriaApi.Core.Pricing;
using Xunit;

namespace TutoriaApi.Tests.Unit.Pricing;

/// <summary>Owner rules (12-18): 1 correction = one student's whole test; per test 3 a day / 7 in total (Licensed,
/// no contract) or 6 / 15 ("Por aluno, sem limite"); only the first 10 open answers; batches never count again.</summary>
public class CorrectionRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 18, 15, 0, 0, DateTimeKind.Utc);

    /// <summary>One student object per attempt: (attempt id, name, slots with text, empty slots).</summary>
    public static byte[] Payload(params (int Attempt, string Name, int[] Slots, int[] Empty)[] tests)
    {
        var arr = new JsonArray();
        foreach (var t in tests)
        {
            var qs = new JsonArray();
            foreach (var s in t.Slots)
                qs.Add(new JsonObject { ["slot"] = s, ["attemptid"] = t.Attempt, ["answer"] = $"<p>resposta {s}</p>", ["quiz_cmid"] = 55 });
            foreach (var s in t.Empty)
                qs.Add(new JsonObject { ["slot"] = s, ["attemptid"] = t.Attempt, ["answer"] = "", ["quiz_cmid"] = 55 });
            arr.Add(new JsonObject { ["id"] = $"m{t.Attempt}", ["name"] = t.Name, ["quiz_cmid"] = 55, ["questions"] = qs });
        }
        return Encoding.UTF8.GetBytes(arr.ToJsonString());
    }

    private static List<PayloadTest> Tests(byte[] payload) => CorrectionRules.Parse(payload, 9)!.Value.Tests;

    private static TestHistory History(bool unit, params (int Slot, DateTime At)[] analyses)
        => new(unit, analyses.Select(a => a.Slot.ToString()).Distinct().ToList(),
            analyses.Select(a => (a.Slot.ToString(), a.At)).ToList());

    [Fact]
    public void LimitsFor_PerStudentGetsMore()
    {
        Assert.Equal(new CorrectionLimits(6, 15), CorrectionRules.LimitsFor(PricingModes.PerStudentUnlimited));
        Assert.Equal(new CorrectionLimits(3, 7), CorrectionRules.LimitsFor(PricingModes.Licensed));
        Assert.Equal(new CorrectionLimits(3, 7), CorrectionRules.LimitsFor(null));
    }

    [Fact]
    public void Parse_KeysByCourseQuizAndAttempt()
    {
        var t = Tests(Payload((101, "Ana", new[] { 1, 2 }, new[] { 3 })))[0];
        Assert.Equal("course:9/quiz:55", t.QuizKey);
        Assert.Equal("attempt:101", t.AttemptKey);
        Assert.Equal("Ana", t.StudentLabel);
        Assert.Equal(new[] { true, true, false }, t.Answers.Select(a => a.HasText));
    }

    [Fact]
    public void Parse_FileWithoutAttemptIds_UsesTheStudent()
    {
        var json = "[{\"matricula\":\"2024-1\",\"name\":\"Bia\",\"questions\":[{\"slot\":1,\"answer\":\"x\"}]}]";
        var t = Tests(Encoding.UTF8.GetBytes(json))[0];
        Assert.Equal("course:9/quiz:none", t.QuizKey);
        Assert.Equal("student:2024-1", t.AttemptKey);
    }

    [Fact]
    public void Parse_NotAnArray_ReturnsNull()
    {
        Assert.Null(CorrectionRules.Parse(Encoding.UTF8.GetBytes("{\"a\":1}"), 9));
        Assert.Null(CorrectionRules.Parse(Encoding.UTF8.GetBytes("not json"), 9));
    }

    [Fact]
    public void FirstAnalysis_TakesOneUnit_EmptyAnswersDontCount()
    {
        var plan = CorrectionRules.Plan(Tests(Payload((1, "A", new[] { 1, 2 }, new[] { 3 }))), _ => null,
            CorrectionRules.LicensedLimits, 10, Now);
        var a = Assert.Single(plan.Accepted);
        Assert.True(a.NeedsUnit);
        Assert.False(a.IsRegrade);
        Assert.Equal(new[] { "1", "2" }, a.ToAnalyse);
    }

    [Fact]
    public void OnlyEmptyAnswers_NeedNoUnit()
    {
        var plan = CorrectionRules.Plan(Tests(Payload((1, "A", Array.Empty<int>(), new[] { 1, 2 }))), _ => null,
            CorrectionRules.LicensedLimits, 0, Now);
        var a = Assert.Single(plan.Accepted);
        Assert.False(a.NeedsUnit);
        Assert.Empty(a.ToAnalyse);
        Assert.False(plan.NothingToRun);
    }

    [Fact]
    public void NewAnswersOfAStartedTest_AreTheSameCorrection_AndDontCountAsAttempts()
    {
        // Per-question view in batches: slots 1-2 analysed 3 times today already; slot 3 arrives now.
        var h = History(true, (1, Now.AddHours(-3)), (1, Now.AddHours(-2)), (1, Now.AddHours(-1)), (2, Now.AddHours(-1)));
        var plan = CorrectionRules.Plan(Tests(Payload((1, "A", new[] { 3 }, Array.Empty<int>()))), _ => h,
            CorrectionRules.LicensedLimits, 0, Now);
        var a = Assert.Single(plan.Accepted);
        Assert.False(a.NeedsUnit);   // the unit was taken at the first analysis; balance 0 doesn't matter
        Assert.False(a.IsRegrade);
        Assert.Equal(new[] { "3" }, a.ToAnalyse);
    }

    [Fact]
    public void Regrade_FourthInADay_IsSkippedWithTheTimeItFreesUp()
    {
        var h = History(true, (1, Now.AddHours(-5)), (1, Now.AddHours(-2)), (1, Now.AddHours(-1)));
        var plan = CorrectionRules.Plan(Tests(Payload((1, "A", new[] { 1 }, Array.Empty<int>()))), _ => h,
            CorrectionRules.LicensedLimits, null, Now);
        var s = Assert.Single(plan.Skipped);
        Assert.Equal(CorrectionSkipReasons.AttemptLimit, s.Reason);
        Assert.Equal(Now.AddHours(-5).AddHours(24), s.AvailableAt);
        Assert.True(plan.NothingToRun);
        Assert.Equal(CorrectionSkipReasons.AttemptLimit, plan.RefusalCode);
    }

    [Fact]
    public void Regrade_PerStudentMode_AllowsSixADay()
    {
        var h = History(true, (1, Now.AddHours(-5)), (1, Now.AddHours(-4)), (1, Now.AddHours(-3)), (1, Now.AddHours(-2)), (1, Now.AddHours(-1)));
        var plan = CorrectionRules.Plan(Tests(Payload((1, "A", new[] { 1 }, Array.Empty<int>()))), _ => h,
            CorrectionRules.PerStudentLimits, null, Now);
        Assert.True(Assert.Single(plan.Accepted).IsRegrade);
    }

    [Fact]
    public void Regrade_EighthInTotal_IsSkippedUntilAReset()
    {
        var days = Enumerable.Range(1, 7).Select(d => (1, Now.AddDays(-d))).ToArray();
        var plan = CorrectionRules.Plan(Tests(Payload((1, "A", new[] { 1 }, Array.Empty<int>()))), _ => History(true, days),
            CorrectionRules.LicensedLimits, null, Now);
        var s = Assert.Single(plan.Skipped);
        Assert.Null(s.AvailableAt);
    }

    [Fact]
    public void AWholeQuizRegrade_SkipsOnlyTheTestsAtTheirLimit()
    {
        var full = History(true, (1, Now.AddHours(-3)), (1, Now.AddHours(-2)), (1, Now.AddHours(-1)));
        var once = History(true, (1, Now.AddHours(-1)));
        var tests = Tests(Payload((1, "A", new[] { 1 }, Array.Empty<int>()), (2, "B", new[] { 1 }, Array.Empty<int>())));
        var plan = CorrectionRules.Plan(tests, t => t.AttemptKey == "attempt:1" ? full : once,
            CorrectionRules.LicensedLimits, null, Now);
        Assert.Equal("attempt:1", Assert.Single(plan.Skipped).Test.AttemptKey);
        Assert.Equal("attempt:2", Assert.Single(plan.Accepted).Test.AttemptKey);
        Assert.False(plan.NothingToRun);
    }

    [Fact]
    public void Balance_RunsOut_NewTestsThatFitGoFirst_TheRestAreListed()
    {
        var tests = Tests(Payload((1, "A", new[] { 1 }, Array.Empty<int>()), (2, "B", new[] { 1 }, Array.Empty<int>()),
            (3, "C", new[] { 1 }, Array.Empty<int>())));
        var plan = CorrectionRules.Plan(tests, _ => null, CorrectionRules.LicensedLimits, 2, Now);
        Assert.Equal(new[] { "attempt:1", "attempt:2" }, plan.Accepted.Select(a => a.Test.AttemptKey));
        var s = Assert.Single(plan.Skipped);
        Assert.Equal(CorrectionSkipReasons.AllowanceExhausted, s.Reason);
    }

    [Fact]
    public void Balance_Zero_StartedTestsStillRun()
    {
        var tests = Tests(Payload((1, "A", new[] { 1 }, Array.Empty<int>()), (2, "B", new[] { 1 }, Array.Empty<int>())));
        var plan = CorrectionRules.Plan(tests, t => t.AttemptKey == "attempt:1" ? History(true, (1, Now.AddDays(-2))) : null,
            CorrectionRules.LicensedLimits, 0, Now);
        Assert.Equal("attempt:1", Assert.Single(plan.Accepted).Test.AttemptKey);
        Assert.Equal(CorrectionSkipReasons.AllowanceExhausted, Assert.Single(plan.Skipped).Reason);
    }

    [Fact]
    public void Balance_ZeroAndOnlyNewTests_RefusesWithTheBalanceCode()
    {
        var plan = CorrectionRules.Plan(Tests(Payload((1, "A", new[] { 1 }, Array.Empty<int>()))), _ => null,
            CorrectionRules.LicensedLimits, 0, Now);
        Assert.True(plan.NothingToRun);
        Assert.Equal(CorrectionSkipReasons.AllowanceExhausted, plan.RefusalCode);
    }

    [Fact]
    public void OnlyTheFirstTenOpenAnswers_AreAnalysed()
    {
        var tests = Tests(Payload((1, "A", Enumerable.Range(1, 12).ToArray(), Array.Empty<int>())));
        var plan = CorrectionRules.Plan(tests, _ => null, CorrectionRules.LicensedLimits, null, Now);
        var a = Assert.Single(plan.Accepted);
        Assert.Equal(Enumerable.Range(1, 10).Select(i => i.ToString()), a.ToAnalyse);
        Assert.Equal(new[] { "11", "12" }, a.OverQuestionLimit);
    }

    [Fact]
    public void TenAnswersAlreadyAnalysed_LaterSlotsStayOutEvenInALaterBatch()
    {
        var h = History(true, Enumerable.Range(1, 10).Select(s => (s, Now.AddDays(-1))).ToArray());
        var plan = CorrectionRules.Plan(Tests(Payload((1, "A", new[] { 11, 12 }, Array.Empty<int>()))), _ => h,
            CorrectionRules.LicensedLimits, null, Now);
        var a = Assert.Single(plan.Accepted);
        Assert.Empty(a.ToAnalyse);
        Assert.Equal(new[] { "11", "12" }, a.OverQuestionLimit);
    }

    [Fact]
    public void Rewrite_DropsSkippedTests_AndMarksAnswersOverTheLimit()
    {
        var payload = Payload((1, "A", Enumerable.Range(1, 11).ToArray(), Array.Empty<int>()), (2, "B", new[] { 1 }, Array.Empty<int>()));
        var (root, tests) = CorrectionRules.Parse(payload, 9)!.Value;
        var full = History(true, (1, Now.AddHours(-3)), (1, Now.AddHours(-2)), (1, Now.AddHours(-1)));
        var plan = CorrectionRules.Plan(tests, t => t.AttemptKey == "attempt:2" ? full : null, CorrectionRules.LicensedLimits, null, Now);
        var output = JsonNode.Parse(CorrectionRules.Rewrite(root, plan))!.AsArray();
        var only = Assert.Single(output)!.AsObject();
        Assert.Equal("A", only["name"]!.GetValue<string>());
        var marked = only["questions"]!.AsArray().Where(q => q!["skip_reason"] != null).Select(q => q!["slot"]!.GetValue<int>());
        Assert.Equal(new[] { 11 }, marked);
    }
}
