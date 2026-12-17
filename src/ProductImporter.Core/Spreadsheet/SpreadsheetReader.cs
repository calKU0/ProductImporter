using System.Globalization;
using System.Text;
using ExcelDataReader;

namespace ProductImporter.Core.Spreadsheet;

/// <summary>
/// Reads xlsx/xlsm/xls/xlsb/csv files without Excel (ExcelDataReader). Replaces Excel Interop:
/// it does not require Office to be installed, leaves no EXCEL.EXE processes behind and is many times faster.
/// Values are read (not formulas).
/// </summary>
public static class SpreadsheetReader
{
    public static readonly IReadOnlyList<string> SupportedExtensions = [".xlsx", ".xlsm", ".xls", ".xlsb", ".csv"];

    public const string FileDialogFilter = "Spreadsheets (*.xlsx;*.xlsm;*.xls;*.xlsb;*.csv)|*.xlsx;*.xlsm;*.xls;*.xlsb;*.csv|All files (*.*)|*.*";

    static SpreadsheetReader()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <param name="path">Path to the file.</param>
    /// <param name="culture">Number formatting culture (current by default - the way Excel displays it).</param>
    public static SheetData Read(string path, CultureInfo? culture = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        culture ??= CultureInfo.CurrentCulture;

        // FileShare.ReadWrite - the file may be open in Excel at the same time
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using IExcelDataReader reader = Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase)
            ? ExcelReaderFactory.CreateCsvReader(stream, new ExcelReaderConfiguration { FallbackEncoding = Encoding.GetEncoding(1250) })
            : ExcelReaderFactory.CreateReader(stream);

        var rawRows = new List<(int RowNumber, string[] Cells)>();
        int rowNumber = 0;
        int maxColumns = 0;
        while (reader.Read())
        {
            rowNumber++;
            var cells = new string[reader.FieldCount];
            int lastNonEmpty = -1;
            for (int i = 0; i < reader.FieldCount; i++)
            {
                cells[i] = FormatValue(reader.GetValue(i), culture);
                if (cells[i].Length > 0)
                {
                    lastNonEmpty = i;
                }
            }

            if (lastNonEmpty < 0)
            {
                continue; // empty row
            }

            maxColumns = Math.Max(maxColumns, lastNonEmpty + 1);
            rawRows.Add((rowNumber, cells));
        }

        if (rawRows.Count == 0)
        {
            return new SheetData(Path.GetFileName(path), [], []);
        }

        string[] headers = Normalize(rawRows[0].Cells, maxColumns);
        var rows = rawRows.Skip(1).Select(r => new SheetRow(r.RowNumber, Normalize(r.Cells, maxColumns))).ToList();
        return new SheetData(Path.GetFileName(path), headers, rows);
    }

    internal static string FormatValue(object? value, CultureInfo culture) => value switch
    {
        null => string.Empty,
        string s => s.Trim(),
        double d => FormatNumber(d, culture),
        float f => FormatNumber(f, culture),
        int i => i.ToString(culture),
        long l => l.ToString(culture),
        decimal m => m.ToString("0.############################", culture),
        bool b => b ? "1" : "0",
        DateTime dt => dt.TimeOfDay == TimeSpan.Zero ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        TimeSpan ts => ts.ToString("c", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, culture)?.Trim() ?? string.Empty,
    };

    private static string FormatNumber(double d, CultureInfo culture)
    {
        // integers (e.g. EAN, codes) without exponential notation or separators
        if (Math.Abs(d) < 1e15 && d == Math.Floor(d))
        {
            return ((long)d).ToString(CultureInfo.InvariantCulture);
        }

        // the double -> decimal conversion rounds to 15 significant digits (as Excel displays),
        // which removes floating-point noise (e.g. 0.30000000000000004)
        if (Math.Abs(d) < 7.9e27)
        {
            return ((decimal)d).ToString("0.############################", culture);
        }

        return d.ToString("G15", culture);
    }

    private static string[] Normalize(string[] cells, int columns)
    {
        if (cells.Length == columns)
        {
            return cells;
        }

        var result = new string[columns];
        for (int i = 0; i < columns; i++)
        {
            result[i] = i < cells.Length ? cells[i] : string.Empty;
        }

        return result;
    }
}
