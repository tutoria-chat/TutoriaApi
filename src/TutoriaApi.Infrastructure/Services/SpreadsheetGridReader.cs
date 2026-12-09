using System.Globalization;
using System.Text;
using ExcelDataReader;

namespace TutoriaApi.Infrastructure.Services;

/// <summary>
/// Reads the first worksheet of an .xlsx or legacy .xls file into a plain grid of trimmed
/// strings, using ExcelDataReader (MIT) row by row. Cells come back typed (numbers as
/// double, dates as DateTime), so <see cref="FormatCell"/> turns them into the text a user
/// sees in Excel: integral numbers without a decimal part ("2024001", never "2024001.0" or
/// "2.024001E6"), zero-padded when the cell has a "000000"-style format.
/// </summary>
public static class SpreadsheetGridReader
{
    static SpreadsheetGridReader()
    {
        // ExcelDataReader needs legacy code pages (Windows-1252 etc.) to decode strings in
        // old .xls (BIFF) files on .NET Core. CodePagesEncodingProvider ships in the shared
        // framework. Registering is idempotent.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>
    /// Returns every row of the first worksheet (row 1 first), each cell formatted and
    /// trimmed. An empty workbook/sheet returns an empty list.
    /// </summary>
    public static List<List<string>> ReadFirstSheet(Stream stream)
    {
        using var reader = ExcelReaderFactory.CreateReader(stream);

        var grid = new List<List<string>>();
        while (reader.Read())
        {
            var rowValues = new List<string>(reader.FieldCount);
            for (int col = 0; col < reader.FieldCount; col++)
            {
                var value = reader.GetValue(col);
                var numberFormat = value is double ? reader.GetNumberFormatString(col) : null;
                rowValues.Add(FormatCell(value, numberFormat).Trim());
            }
            grid.Add(rowValues);
        }
        return grid;
    }

    /// <summary>Formats a typed cell value the way it reads in the spreadsheet.</summary>
    public static string FormatCell(object? value, string? numberFormat = null)
    {
        switch (value)
        {
            case null:
                return string.Empty;
            case string s:
                return s;
            case double d:
                return FormatNumber(d, numberFormat);
            case float f:
                return FormatNumber(f, numberFormat);
            case decimal m:
                return FormatNumber((double)m, numberFormat);
            case bool b:
                return b ? "TRUE" : "FALSE";
            case DateTime dt:
                return dt.TimeOfDay == TimeSpan.Zero
                    ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            case IFormattable formattable:
                return formattable.ToString(null, CultureInfo.InvariantCulture);
            default:
                return value.ToString() ?? string.Empty;
        }
    }

    private static string FormatNumber(double d, string? numberFormat)
    {
        if (double.IsNaN(d) || double.IsInfinity(d))
            return d.ToString(CultureInfo.InvariantCulture);

        if (Math.Floor(d) == d)
        {
            // "000000"-style format: Excel shows the number zero-padded (e.g. matrícula 007).
            if (!string.IsNullOrEmpty(numberFormat) && numberFormat.All(ch => ch == '0'))
                return d.ToString(numberFormat, CultureInfo.InvariantCulture);

            // Integral: plain digits, no ".0" and no scientific notation.
            return d.ToString("0", CultureInfo.InvariantCulture);
        }

        // Shortest round-trippable form with a '.' decimal separator.
        return d.ToString(CultureInfo.InvariantCulture);
    }
}
