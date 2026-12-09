using System.Globalization;
using System.Text;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;

namespace TutoriaApi.Infrastructure.Export;

/// <summary>Columns of the Provas grade export (CSV and XLSX share them), in Portuguese.</summary>
public static class ExamExport
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static List<string> Header(ExamGradebook book)
    {
        var header = new List<string> { "Matrícula", "Nome", "Tentativa", "Situação", "Entregue em" };
        header.AddRange(book.Questions.Select(q => $"Q{q.Position} ({Number(q.Points)} pts)"));
        // No integrity signals in grade files: they leave the platform without the "signal, not
        // verdict" context (CNE/CP 1/2026 Art. 41 X); they stay on screen, labelled as signals.
        header.AddRange(new[] { "Nota", "Máximo", "%", "Liberada em" });
        return header;
    }

    public static List<object?> Row(ExamGradebook book, ExamGradebookRow r)
    {
        var row = new List<object?> { r.Matricula, r.Name, r.AttemptNumber, Situation(r), Local(r.SubmittedAt) };
        row.AddRange(book.Questions.Select(q => (object?)r.QuestionPoints.GetValueOrDefault(q.Id)));
        row.AddRange(new object?[] { r.Score, r.MaxScore, r.Percent, Local(r.ReleasedAt) });
        return row;
    }

    public static string Situation(ExamGradebookRow r) => r switch
    {
        { ReleasedAt: not null } => "Nota liberada",
        { ReviewStatus: ExamRules.ReviewApproved } => "Corrigida",
        { Status: ExamRules.AttemptInProgress } => "Em andamento",
        { Status: ExamRules.AttemptExpired } => "Tempo esgotado",
        _ => "Entregue (a corrigir)",
    };

    /// <summary>Brasília time, as the professors read it.</summary>
    private static DateTime? Local(DateTime? utc)
    {
        if (utc == null) return null;
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc.Value, DateTimeKind.Utc), tz);
        }
        catch (TimeZoneNotFoundException)
        {
            return utc.Value.AddHours(-3);
        }
    }

    private static string Number(decimal value) => value.ToString("0.##", PtBr);

    /// <summary>
    /// CSV for Excel in Portuguese: UTF-8 with BOM, ";" separator, decimal comma. Cells that
    /// start with = + - @ get a leading apostrophe so a name can never run as a formula.
    /// </summary>
    public static byte[] Csv(IReadOnlyList<string> header, IEnumerable<IReadOnlyList<object?>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', header.Select(Cell)));
        foreach (var row in rows) sb.AppendLine(string.Join(';', row.Select(Cell)));
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static string Cell(object? value)
    {
        var text = value switch
        {
            null => "",
            decimal d => d.ToString("0.##", PtBr),
            int i => i.ToString(CultureInfo.InvariantCulture),
            DateTime dt => dt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };
        if (text.Length > 0 && "=+-@\t\r".Contains(text[0]) && value is not decimal and not int) text = "'" + text;
        return text.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }

    public static string FileName(ExamGradebook book, string extension)
    {
        var slug = new string(book.Title.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray());
        while (slug.Contains("--")) slug = slug.Replace("--", "-");
        slug = slug.Trim('-');
        if (slug.Length > 50) slug = slug[..50].Trim('-');
        return $"notas-{(slug.Length > 0 ? slug : "prova")}-{book.ExamId}.{extension}";
    }
}
