using ClosedXML.Excel;

namespace ProductImporter.Core.Spreadsheet;

/// <summary>Writes a report (e.g. a validation result) to an xlsx file - without Excel Interop.</summary>
public static class ReportWriter
{
    public static void Write(string path, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, string sheetName = "Report")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);

        using var workbook = new XLWorkbook();
        IXLWorksheet sheet = workbook.Worksheets.Add(sheetName);

        for (int c = 0; c < headers.Count; c++)
        {
            sheet.Cell(1, c + 1).Value = headers[c];
        }

        int r = 2;
        foreach (IReadOnlyList<string> row in rows)
        {
            for (int c = 0; c < row.Count; c++)
            {
                // always text - codes with leading zeros must not turn into numbers
                sheet.Cell(r, c + 1).SetValue(row[c] ?? string.Empty);
            }

            r++;
        }

        IXLRange header = sheet.Range(1, 1, 1, Math.Max(headers.Count, 1));
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
        sheet.SheetView.FreezeRows(1);
        if (headers.Count > 0)
        {
            sheet.Range(1, 1, Math.Max(r - 1, 1), headers.Count).SetAutoFilter();
        }

        sheet.Columns().AdjustToContents(1, Math.Min(r, 500), 8, 80);
        workbook.SaveAs(path);
    }
}
