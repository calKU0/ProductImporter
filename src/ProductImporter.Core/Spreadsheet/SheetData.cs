namespace ProductImporter.Core.Spreadsheet;

/// <summary>A data row from a sheet. <see cref="SourceRowNumber"/> is the row number in Excel (for messages).</summary>
public sealed record SheetRow(int SourceRowNumber, string[] Cells);

/// <summary>Contents of the first sheet: the first row holds headers, the following rows hold data.</summary>
public sealed class SheetData
{
    public SheetData(string fileName, IReadOnlyList<string> headers, IReadOnlyList<SheetRow> rows)
    {
        FileName = fileName;
        Headers = headers;
        Rows = rows;
    }

    public string FileName { get; }

    public IReadOnlyList<string> Headers { get; }

    public IReadOnlyList<SheetRow> Rows { get; }

    public int ColumnCount => Headers.Count;
}
