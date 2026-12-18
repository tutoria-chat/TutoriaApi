using TutoriaApi.Core.Exceptions;

namespace TutoriaApi.Core.Pricing;

/// <summary>
/// The pricing engine (version 3). Pure: no I/O, decimal arithmetic only. Every price shown in the
/// dashboard, the PDF and a contract comes from here.
///
/// Licensed: price per student = sum of the blocks the student has, EACH rounded up to the cent
/// before adding. Platform (every student) = 4.990 ÷ contract students; Central de apoio =
/// expected messages × 0,04; correction = corrections per year × 0,80 ÷ 12.
/// </summary>
public static class PricingCalculator
{
    private static readonly string[] Types = { StudentTypes.ChatOnly, StudentTypes.Both, StudentTypes.GradingOnly };

    /// <summary>Rounds up to the cent (never below the exact value).</summary>
    public static decimal CeilCent(decimal value) => Math.Ceiling(value * 100m) / 100m;

    // ---------------- Blocks ----------------

    public static decimal PlatformBlock(int contractStudents)
    {
        if (contractStudents <= 0) throw Invalid("Informe pelo menos um aluno.");
        return CeilCent(PricingCatalog.PlatformMonthly / contractStudents);
    }

    /// <summary>The lowest platform block a negotiation may reach (half the platform value).</summary>
    public static decimal PlatformFloor(int contractStudents)
    {
        if (contractStudents <= 0) throw Invalid("Informe pelo menos um aluno.");
        return CeilCent(PricingCatalog.PlatformFloorMonthly / contractStudents);
    }

    public static decimal ChatBlock(int messageLimit)
    {
        if (!PricingCatalog.MessageOptions.TryGetValue(messageLimit, out var expected))
            throw Invalid("Limite de mensagens inválido. Use 50, 100 ou 200.");
        return CeilCent(expected * PricingCatalog.PricePerExpectedMessage);
    }

    public static decimal GradingBlock(int correctionsPerYear)
    {
        if (!PricingCatalog.CorrectionOptions.Contains(correctionsPerYear))
            throw Invalid("Correções por aluno por ano inválidas. Use 16, 24, 32, 48 ou 60.");
        return CeilCent(correctionsPerYear * PricingCatalog.PricePerCorrection / 12m);
    }

    // ---------------- Scenarios ----------------

    /// <summary>Prices one scenario. Negotiated prices replace the computed price of their type.</summary>
    public static Scenario Price(ScenarioInput input)
    {
        Validate(input.Students, input.LengthMonths, input.SetupFee);
        return input.Mode switch
        {
            PricingModes.PerStudentUnlimited => PricePerStudent(input),
            PricingModes.Licensed => PriceLicensed(input),
            _ => throw Invalid("Forma de cobrar inválida."),
        };
    }

    /// <summary>
    /// "Por aluno, sem limite" plus every Licensed combination of the options that apply: the message
    /// axis only when someone has the Central de apoio, the correction axis only when someone has correction.
    /// </summary>
    public static SimulationResult Simulate(SimulationInput input)
    {
        Validate(input.Students, input.LengthMonths, input.SetupFee);
        var s = input.Students;
        NegotiatedPrices? Negotiated(string key)
            => input.Negotiated != null && input.Negotiated.TryGetValue(key, out var n) ? n : null;

        var perStudent = Price(new ScenarioInput(PricingModes.PerStudentUnlimited, s, input.LengthMonths,
            SetupFee: input.SetupFee, ChargeSetup: input.ChargeSetup, Negotiated: Negotiated(PerStudentKey)));

        var messageAxis = s.HasChat ? PricingCatalog.MessageOptions.Keys.OrderBy(k => k).ToList() : new List<int>();
        var correctionAxis = s.HasGrading ? PricingCatalog.CorrectionOptions.ToList() : new List<int>();

        var licensed = new List<Scenario>();
        foreach (var limit in messageAxis.Count > 0 ? messageAxis.Select(m => (int?)m) : new int?[] { null })
        {
            foreach (var corrections in correctionAxis.Count > 0 ? correctionAxis.Select(c => (int?)c) : new int?[] { null })
            {
                var key = LicensedKey(limit, corrections);
                var scenario = Price(new ScenarioInput(PricingModes.Licensed, s, input.LengthMonths, limit, corrections,
                    input.SetupFee, input.ChargeSetup, Negotiated(key)));
                var saving = perStudent.MonthlyTotal - scenario.MonthlyTotal;
                licensed.Add(scenario with { SavingPerMonth = saving > 0 ? saving : null });
            }
        }

        // Cheapest overall by monthly total; a tie keeps the per-student mode (simplest to explain).
        var cheapest = perStudent;
        foreach (var scenario in licensed)
            if (scenario.MonthlyTotal < cheapest.MonthlyTotal) cheapest = scenario;

        perStudent = perStudent with { IsCheapest = cheapest.Key == perStudent.Key };
        licensed = licensed.Select(x => x with { IsCheapest = x.Key == cheapest.Key }).ToList();

        return new SimulationResult(PricingCatalog.Version, perStudent, licensed, messageAxis, correctionAxis, cheapest.Key);
    }

    public const string PerStudentKey = "per_student";

    public static string LicensedKey(int? messageLimit, int? correctionsPerYear)
        => $"licensed:{messageLimit?.ToString() ?? "-"}:{correctionsPerYear?.ToString() ?? "-"}";

    // ---------------- Break-even ----------------

    /// <summary>
    /// Smallest number of students (all of one type) at which the Licensed price per student is strictly
    /// below the "Por aluno, sem limite" price of the same modules; null when it never is.
    /// The platform block is ceil(4990 / n) and the Licensed price must be at most reference − 0,01, so
    /// n ≥ 4990 / (reference − other blocks − 0,01).
    /// </summary>
    public static int? BreakEvenStudents(string type, int? messageLimit, int? correctionsPerYear)
    {
        var blocks = type switch
        {
            StudentTypes.ChatOnly => ChatBlock(Require(messageLimit)),
            StudentTypes.Both => ChatBlock(Require(messageLimit)) + GradingBlock(Require(correctionsPerYear)),
            StudentTypes.GradingOnly => GradingBlock(Require(correctionsPerYear)),
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };
        var room = PricingCatalog.PerStudentPrice(type) - blocks - 0.01m;
        if (room < 0.01m) return null; // the platform block is never below R$ 0,01
        var n = (int)Math.Ceiling(PricingCatalog.PlatformMonthly / room);
        return n;
    }

    // ---------------- Visibility ----------------

    /// <summary>
    /// The default view of the Calculadora (used live in front of customers): no blocks, minimums or
    /// break-even. "Below the minimum" stays as a flag, without the number.
    /// </summary>
    public static Scenario Redact(Scenario s) => s with
    {
        Blocks = null,
        Minimums = null,
        BreakEvens = Array.Empty<BreakEven>(),
        Lines = s.Lines.Select(l => l with { Minimum = null }).ToList(),
    };

    public static SimulationResult Redact(SimulationResult r) => r with
    {
        PerStudent = Redact(r.PerStudent),
        Licensed = r.Licensed.Select(Redact).ToList(),
    };

    // ---------------- Internals ----------------

    private static Scenario PricePerStudent(ScenarioInput input)
    {
        var computed = new TypePrices(PricingCatalog.PerStudentChatOnly, PricingCatalog.PerStudentBoth,
            PricingCatalog.PerStudentGradingOnly);
        var minimums = new TypePrices(PricingCatalog.PerStudentChatOnlyMinimum, PricingCatalog.PerStudentBothMinimum,
            PricingCatalog.PerStudentGradingOnlyMinimum);
        return Build(input, PerStudentKey, computed, minimums, blocks: null, correctionsIncluded: null,
            breakEvens: Array.Empty<BreakEven>());
    }

    private static Scenario PriceLicensed(ScenarioInput input)
    {
        var s = input.Students;
        if (s.HasChat && input.MessageLimit == null)
            throw Invalid("Escolha o limite de mensagens por aluno por mês.");
        if (s.HasGrading && input.CorrectionsPerYear == null)
            throw Invalid("Escolha as correções por aluno por ano.");

        // An option without students of its module is ignored, so the grid keeps one axis.
        var limit = s.HasChat ? input.MessageLimit : null;
        var corrections = s.HasGrading ? input.CorrectionsPerYear : null;

        var platform = PlatformBlock(s.Total);
        var floor = PlatformFloor(s.Total);
        var chat = limit.HasValue ? ChatBlock(limit.Value) : 0m;
        var grading = corrections.HasValue ? GradingBlock(corrections.Value) : 0m;

        var computed = new TypePrices(platform + chat, platform + chat + grading, platform + grading);
        var minimums = new TypePrices(floor + chat, floor + chat + grading, floor + grading);
        int? included = corrections.HasValue
            ? (int)((long)(s.Both + s.GradingOnly) * corrections.Value * input.LengthMonths / 12)
            : null;

        var breakEvens = new List<BreakEven>();
        if (s.ChatOnly > 0) breakEvens.Add(new(StudentTypes.ChatOnly, BreakEvenStudents(StudentTypes.ChatOnly, limit, null)));
        if (s.Both > 0) breakEvens.Add(new(StudentTypes.Both, BreakEvenStudents(StudentTypes.Both, limit, corrections)));
        if (s.GradingOnly > 0) breakEvens.Add(new(StudentTypes.GradingOnly, BreakEvenStudents(StudentTypes.GradingOnly, null, corrections)));

        return Build(input with { MessageLimit = limit, CorrectionsPerYear = corrections }, LicensedKey(limit, corrections),
            computed, minimums, new LicensedBlocks(platform, chat, grading, floor), included, breakEvens);
    }

    private static Scenario Build(ScenarioInput input, string key, TypePrices computed, TypePrices minimums,
        LicensedBlocks? blocks, int? correctionsIncluded, IReadOnlyList<BreakEven> breakEvens)
    {
        var s = input.Students;
        var lines = new List<TypeLine>();
        decimal Final(string type)
        {
            var negotiated = input.Negotiated?.For(type);
            if (negotiated.HasValue && negotiated.Value < 0) throw Invalid("Preço negociado inválido.");
            return negotiated.HasValue ? Math.Round(negotiated.Value, 2, MidpointRounding.AwayFromZero) : computed.For(type);
        }

        var prices = new TypePrices(
            s.ChatOnly > 0 ? Final(StudentTypes.ChatOnly) : 0m,
            s.Both > 0 ? Final(StudentTypes.Both) : 0m,
            s.GradingOnly > 0 ? Final(StudentTypes.GradingOnly) : 0m);

        foreach (var type in Types)
        {
            var count = s.Count(type);
            if (count == 0) continue;
            var price = prices.For(type);
            var negotiated = input.Negotiated?.For(type) is decimal n && Math.Round(n, 2, MidpointRounding.AwayFromZero) != computed.For(type);
            lines.Add(new TypeLine(type, count, price, count * price, minimums.For(type),
                BelowMinimum: price < minimums.For(type), Negotiated: negotiated));
        }

        var monthly = lines.Sum(l => l.MonthlyTotal);
        var contract = monthly * input.LengthMonths;
        var setup = input.ChargeSetup ? input.SetupFee : 0m;

        var schedule = Enumerable.Range(1, input.LengthMonths)
            .Select(m => new PaymentRow(m, m == 1 ? setup : 0m, monthly, monthly + (m == 1 ? setup : 0m)))
            .ToList();

        return new Scenario
        {
            Key = key,
            Mode = input.Mode,
            MessageLimit = input.MessageLimit,
            CorrectionsPerYear = input.CorrectionsPerYear,
            LengthMonths = input.LengthMonths,
            Students = s,
            Prices = prices,
            Lines = lines,
            MonthlyTotal = monthly,
            ContractTotal = contract,
            SetupFee = input.SetupFee,
            ChargeSetup = input.ChargeSetup,
            TotalWithSetup = contract + setup,
            AveragePerStudent = Math.Round(monthly / s.Total, 2, MidpointRounding.AwayFromZero),
            CorrectionsIncluded = correctionsIncluded,
            Schedule = schedule,
            Blocks = blocks,
            Minimums = minimums,
            BreakEvens = breakEvens,
        };
    }

    private static void Validate(StudentCounts s, int lengthMonths, decimal setupFee)
    {
        if (s.ChatOnly < 0 || s.Both < 0 || s.GradingOnly < 0)
            throw Invalid("O número de alunos não pode ser negativo.");
        if (s.ChatOnly > PricingCatalog.MaxStudentsPerType || s.Both > PricingCatalog.MaxStudentsPerType
            || s.GradingOnly > PricingCatalog.MaxStudentsPerType)
            throw Invalid("Número de alunos acima do permitido.");
        if (s.Total == 0) throw Invalid("Informe pelo menos um aluno.");
        if (!PricingCatalog.LengthOptions.Contains(lengthMonths))
            throw Invalid("Prazo inválido. Use 6 ou 12 meses.");
        if (setupFee < 0) throw Invalid("Implantação inválida.");
    }

    private static int Require(int? value)
        => value ?? throw Invalid("Opção do Licenciado não informada.");

    private static ApiErrorException Invalid(string message) => new(400, "invalid_pricing_input", message);
}
