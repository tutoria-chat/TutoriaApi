using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TutoriaApi.Core.Pricing;

/// <summary>Analyses allowed for one student's test: in a rolling 24 hours and in total (since the last reset).</summary>
public record CorrectionLimits(int PerDay, int Total);

/// <summary>Why a test (or one of its answers) was not sent to the AI.</summary>
public static class CorrectionSkipReasons
{
    /// <summary>The test reached its analyses in 24 hours or in total.</summary>
    public const string AttemptLimit = "correction_attempt_limit";
    /// <summary>A Licensed contract has no corrections left for a new test.</summary>
    public const string AllowanceExhausted = "correction_allowance_exhausted";
    /// <summary>Beyond the first 10 open answers of the test (system limitation).</summary>
    public const string QuestionLimit = "question_limit";
}

/// <summary>One answer of a test in a grading payload.</summary>
public record PayloadAnswer(string AnswerKey, bool HasText);

/// <summary>One student's test in a grading payload (one array element).</summary>
public record PayloadTest(int Index, string QuizKey, string AttemptKey, string StudentLabel, IReadOnlyList<PayloadAnswer> Answers);

/// <summary>What the ledger already knows about a test.</summary>
public record TestHistory(
    bool UnitConsumed,
    /// <summary>Every answer key ever analysed for the test (for the 10-question cap; resets don't change it).</summary>
    IReadOnlyCollection<string> KnownAnswerKeys,
    /// <summary>Analyses since the last reset: answer key and time.</summary>
    IReadOnlyList<(string AnswerKey, DateTime At)> Analyses);

public record PlannedTest(
    PayloadTest Test,
    /// <summary>Answer keys sent to the AI now.</summary>
    IReadOnlyList<string> ToAnalyse,
    /// <summary>Answer keys beyond the first 10 open answers (not analysed, the professor is told).</summary>
    IReadOnlyList<string> OverQuestionLimit,
    bool NeedsUnit,
    bool IsRegrade);

public record SkippedTest(
    PayloadTest Test,
    string Reason,
    /// <summary>For the 24-hour limit: when the next analysis is allowed again (UTC). Null = only a reset frees it.</summary>
    DateTime? AvailableAt);

public record CorrectionPlan(IReadOnlyList<PlannedTest> Accepted, IReadOnlyList<SkippedTest> Skipped)
{
    /// <summary>True when nothing can run although something needed the AI: the caller refuses the request.</summary>
    public bool NothingToRun => Skipped.Count > 0 && Accepted.All(a => a.ToAnalyse.Count == 0);

    /// <summary>The code to refuse with: the balance first (the institution must act), else the attempt limit.</summary>
    public string RefusalCode => Skipped.Any(s => s.Reason == CorrectionSkipReasons.AllowanceExhausted)
        ? CorrectionSkipReasons.AllowanceExhausted
        : CorrectionSkipReasons.AttemptLimit;
}

/// <summary>
/// Correction rules (pricing v3). 1 correction = one student's whole test: it takes one unit of a Licensed
/// contract's balance the first time any of its answers is analysed; batches ("only new answers") and
/// re-grades stay inside it. A test's analyses = the highest number of times any one of its answers was
/// analysed since the last super admin reset. Only the first 10 open answers of a test are analysed.
/// Pure: no clock, no database.
/// </summary>
public static class CorrectionRules
{
    public static readonly CorrectionLimits LicensedLimits =
        new(PricingCatalog.CorrectionAnalysesPerDayLicensed, PricingCatalog.CorrectionAnalysesTotalLicensed);
    public static readonly CorrectionLimits PerStudentLimits =
        new(PricingCatalog.CorrectionAnalysesPerDayPerStudent, PricingCatalog.CorrectionAnalysesTotalPerStudent);

    /// <summary>"Por aluno, sem limite" pays more per student: 6 a day, 15 in total. Licensed and no contract: 3 and 7.</summary>
    public static CorrectionLimits LimitsFor(string? pricingMode)
        => pricingMode == PricingModes.PerStudentUnlimited ? PerStudentLimits : LicensedLimits;

    private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);

    /// <summary>Answer text as the worker reads it (same field names), tags removed.</summary>
    public static string AnswerText(JsonObject q)
    {
        foreach (var name in new[] { "answer", "answer_text", "response", "responsesummary" })
        {
            if (q[name] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
            {
                var text = s.Contains('<') && s.Contains('>') ? Tags.Replace(s, " ") : s;
                text = System.Net.WebUtility.HtmlDecode(text).Trim();
                if (text.Length > 0)
                    return text;
            }
        }
        return string.Empty;
    }

    private static string? Str(JsonObject o, string name)
    {
        var node = o[name];
        if (node is not JsonValue v)
            return null;
        if (v.TryGetValue<string>(out var s))
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        if (v.TryGetValue<long>(out var l))
            return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (v.TryGetValue<double>(out var d))
            return d.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return null;
    }

    /// <summary>
    /// Reads the grading payload ([{id, name, email, quiz_cmid, questions:[{slot, attemptid, answer}]}]).
    /// The test is the Moodle attempt id; without one (a file uploaded in the dashboard) it is the student
    /// in that course and quiz. Returns null when the payload is not an array of objects.
    /// </summary>
    public static (JsonArray Root, List<PayloadTest> Tests)? Parse(byte[] payload, int courseId)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(payload);
        }
        catch (JsonException)
        {
            return null;
        }
        if (root is not JsonArray array)
            return null;

        var tests = new List<PayloadTest>();
        for (var i = 0; i < array.Count; i++)
        {
            if (array[i] is not JsonObject s)
                continue;
            var questions = s["questions"] as JsonArray ?? new JsonArray();
            string? quiz = Str(s, "quiz_cmid") ?? Str(s, "cmid");
            string? attempt = null;
            var answers = new List<PayloadAnswer>();
            foreach (var qn in questions)
            {
                if (qn is not JsonObject q)
                    continue;
                quiz ??= Str(q, "quiz_cmid") ?? Str(q, "cmid");
                attempt ??= Str(q, "attemptid");
                var slot = Str(q, "slot") ?? $"#{answers.Count + 1}";
                answers.Add(new PayloadAnswer(slot, AnswerText(q).Length > 0));
            }
            var student = Str(s, "id") ?? Str(s, "matricula") ?? Str(s, "userid") ?? Str(s, "idnumber")
                ?? Str(s, "student_id") ?? Str(s, "email") ?? Str(s, "name") ?? $"row{i + 1}";
            var label = Str(s, "name") ?? Str(s, "email") ?? student;
            var attemptKey = attempt != null ? $"attempt:{attempt}" : $"student:{student}";
            tests.Add(new PayloadTest(i, $"course:{courseId}/quiz:{quiz ?? "none"}", Truncate(attemptKey, 100), label, answers));
        }
        return (array, tests);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    /// <summary>Slot order: numeric slots by number, anything else after them by text.</summary>
    public static int CompareKeys(string a, string b)
    {
        var na = int.TryParse(a, out var ia);
        var nb = int.TryParse(b, out var ib);
        if (na && nb) return ia.CompareTo(ib);
        if (na) return -1;
        if (nb) return 1;
        return string.CompareOrdinal(a, b);
    }

    /// <summary>The (at most 10) open answers of a test that may be analysed: those analysed before come first,
    /// then new ones in slot order.</summary>
    public static HashSet<string> AllowedKeys(IEnumerable<string> known, IEnumerable<string> sentWithText)
    {
        var allowed = new List<string>();
        foreach (var k in known.Distinct().OrderBy(k => k, Comparer<string>.Create(CompareKeys)))
            if (allowed.Count < PricingCatalog.MaxOpenQuestionsPerTest) allowed.Add(k);
        foreach (var k in sentWithText.Distinct().Where(k => !allowed.Contains(k)).OrderBy(k => k, Comparer<string>.Create(CompareKeys)))
            if (allowed.Count < PricingCatalog.MaxOpenQuestionsPerTest) allowed.Add(k);
        return allowed.ToHashSet();
    }

    /// <summary>
    /// Decides, test by test in payload order, what goes to the AI. <paramref name="balance"/> = corrections left
    /// on a Licensed contract, null = no balance (per student or no contract).
    /// </summary>
    public static CorrectionPlan Plan(
        IReadOnlyList<PayloadTest> tests,
        Func<PayloadTest, TestHistory?> history,
        CorrectionLimits limits,
        int? balance,
        DateTime nowUtc)
    {
        var accepted = new List<PlannedTest>();
        var skipped = new List<SkippedTest>();
        var left = balance;
        var since = nowUtc.AddHours(-24);
        // A payload may repeat a test (two rows of one attempt): the repeats follow the first decision.
        var first = new Dictionary<(string, string), object>();

        foreach (var test in tests)
        {
            if (first.TryGetValue((test.QuizKey, test.AttemptKey), out var decided))
            {
                if (decided is SkippedTest st)
                    skipped.Add(st with { Test = test });
                else if (decided is PlannedTest pt)
                    accepted.Add(pt with { Test = test, NeedsUnit = false });
                continue;
            }
            var h = history(test);
            var withText = test.Answers.Where(a => a.HasText).Select(a => a.AnswerKey).Distinct().ToList();
            var allowed = AllowedKeys(h?.KnownAnswerKeys ?? Array.Empty<string>(), withText);
            var toAnalyse = withText.Where(allowed.Contains).ToList();
            var over = withText.Where(k => !allowed.Contains(k)).ToList();

            if (toAnalyse.Count == 0)
            {
                accepted.Add(new PlannedTest(test, toAnalyse, over, false, false));
                first[(test.QuizKey, test.AttemptKey)] = accepted[^1];
                continue;
            }

            var past = h?.Analyses ?? Array.Empty<(string AnswerKey, DateTime At)>();
            var overTotal = false;
            DateTime? freeAt = null;
            var regrade = false;
            foreach (var key in toAnalyse)
            {
                var all = past.Where(a => a.AnswerKey == key).Select(a => a.At).ToList();
                if (all.Count > 0) regrade = true;
                if (all.Count + 1 > limits.Total)
                {
                    overTotal = true;
                    continue;
                }
                var day = all.Where(t => t > since).OrderBy(t => t).ToList();
                if (day.Count + 1 > limits.PerDay)
                {
                    var at = day[day.Count - limits.PerDay].AddHours(24);
                    freeAt = freeAt == null || at > freeAt ? at : freeAt;
                }
            }
            if (overTotal || freeAt != null)
            {
                skipped.Add(new SkippedTest(test, CorrectionSkipReasons.AttemptLimit, overTotal ? null : freeAt));
                first[(test.QuizKey, test.AttemptKey)] = skipped[^1];
                continue;
            }

            var needsUnit = h == null || !h.UnitConsumed;
            if (needsUnit && left != null)
            {
                if (left <= 0)
                {
                    skipped.Add(new SkippedTest(test, CorrectionSkipReasons.AllowanceExhausted, null));
                    first[(test.QuizKey, test.AttemptKey)] = skipped[^1];
                    continue;
                }
                left--;
            }
            accepted.Add(new PlannedTest(test, toAnalyse, over, needsUnit, regrade));
            first[(test.QuizKey, test.AttemptKey)] = accepted[^1];
        }
        return new CorrectionPlan(accepted, skipped);
    }

    /// <summary>
    /// The payload the worker gets: skipped tests removed, and answers beyond the first 10 marked
    /// <c>skip_reason: "question_limit"</c> (the worker writes a note instead of calling the AI).
    /// </summary>
    public static byte[] Rewrite(JsonArray root, CorrectionPlan plan)
    {
        var drop = plan.Skipped.Select(s => s.Test.Index).ToHashSet();
        var over = plan.Accepted.GroupBy(a => a.Test.Index)
            .ToDictionary(g => g.Key, g => g.First().OverQuestionLimit.ToHashSet());
        var output = new JsonArray();
        for (var i = 0; i < root.Count; i++)
        {
            if (drop.Contains(i))
                continue;
            var node = root[i]?.DeepClone();
            if (node is JsonObject s && over.TryGetValue(i, out var keys) && keys.Count > 0
                && s["questions"] is JsonArray qs)
            {
                var n = 0;
                foreach (var qn in qs)
                {
                    if (qn is not JsonObject q)
                        continue;
                    n++;
                    if (keys.Contains(Str(q, "slot") ?? $"#{n}"))
                        q["skip_reason"] = CorrectionSkipReasons.QuestionLimit;
                }
            }
            output.Add(node);
        }
        return JsonSerializer.SerializeToUtf8Bytes(output);
    }
}
