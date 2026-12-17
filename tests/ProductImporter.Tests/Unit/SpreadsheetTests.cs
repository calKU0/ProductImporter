using System.Globalization;
using ClosedXML.Excel;
using ProductImporter.Core.Photos;
using ProductImporter.Core.Spreadsheet;

namespace ProductImporter.Tests.Unit;

public class SpreadsheetReaderTests
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    [Fact]
    public void Reads_xlsx_values_like_excel_displays_them()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ik_{Guid.NewGuid():N}.xlsx");
        try
        {
            using (var workbook = new XLWorkbook())
            {
                IXLWorksheet sheet = workbook.AddWorksheet("Arkusz1");
                sheet.Cell(1, 1).Value = "Kod";
                sheet.Cell(1, 2).Value = "Waga";
                sheet.Cell(1, 3).Value = "EAN";
                sheet.Cell(1, 4).Value = "Suma";
                sheet.Cell(2, 1).Value = "0323173";            // text with a leading zero
                sheet.Cell(2, 2).Value = 12.5;
                sheet.Cell(2, 3).Value = 5901234567890;        // long integer
                sheet.Cell(2, 4).FormulaA1 = "B2*2";            // formula -> value, not the formula text
                sheet.Cell(4, 1).Value = "B-2";                 // row 3 empty
                sheet.Cell(4, 2).Value = 0.1 + 0.2;
                // Excel stores the computed formula value - do the same here
                workbook.SaveAs(path, new SaveOptions { EvaluateFormulasBeforeSaving = true });
            }

            SheetData data = SpreadsheetReader.Read(path, Polish);

            Assert.Equal(["Kod", "Waga", "EAN", "Suma"], data.Headers);
            Assert.Equal(2, data.Rows.Count);
            Assert.Equal("25", data.Rows[0].Cells[3]); // formula value, not "=B2*2"
            Assert.Equal(["0323173", "12,5", "5901234567890", "25"], data.Rows[0].Cells);
            Assert.Equal(2, data.Rows[0].SourceRowNumber);
            Assert.Equal(4, data.Rows[1].SourceRowNumber);
            Assert.Equal("0,3", data.Rows[1].Cells[1]);
            Assert.Equal(string.Empty, data.Rows[1].Cells[3]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Reads_csv()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ik_{Guid.NewGuid():N}.csv");
        try
        {
            File.WriteAllText(path, "Kod towaru;URL zdjęcia\nABC;https://example.com/a.jpg\n", new System.Text.UTF8Encoding(true));
            SheetData data = SpreadsheetReader.Read(path, Polish);
            Assert.Equal(["Kod towaru", "URL zdjęcia"], data.Headers);
            Assert.Equal(["ABC", "https://example.com/a.jpg"], data.Rows.Single().Cells);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Report_writer_keeps_codes_as_text()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ik_{Guid.NewGuid():N}.xlsx");
        try
        {
            ReportWriter.Write(path, ["Wiersz", "Kod"], [["2", "0323173"]]);
            using var workbook = new XLWorkbook(path);
            Assert.Equal("0323173", workbook.Worksheet(1).Cell(2, 2).GetString());
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class ImageFormatTests
{
    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0 }, "jpg")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 }, "png")]
    [InlineData(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a', 0, 0, 0, 0, 0, 0 }, "gif")]
    [InlineData(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 0, 0, 0, 0, (byte)'W', (byte)'E', (byte)'B', (byte)'P' }, "webp")]
    [InlineData(new byte[] { (byte)'<', (byte)'h', (byte)'t', (byte)'m', (byte)'l', (byte)'>', 0, 0, 0, 0, 0, 0 }, null)]
    public void Detects_format_by_signature(byte[] data, string? expected) => Assert.Equal(expected, ImageFormat.Detect(data));

    [Theory]
    [InlineData("https://example.com/a.jpg", true)]
    [InlineData("http://example.com/a.png", true)]
    [InlineData(@"C:\zdjecia\a.jpg", true)]
    [InlineData(@"\\serwer\zdjecia\a.jpg", true)]
    [InlineData("ftp://example.com/a.jpg", false)]
    [InlineData("zdjecie.jpg", false)]
    [InlineData("", false)]
    public void Validates_photo_source(string source, bool valid) => Assert.Equal(valid, ImageDownloader.TryValidateSource(source, out _));
}
