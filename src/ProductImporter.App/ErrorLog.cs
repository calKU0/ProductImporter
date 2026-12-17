namespace ProductImporter.App;

/// <summary>Writes unhandled exceptions to %LOCALAPPDATA%\ProductImporter\logs.</summary>
internal static class ErrorLog
{
    public static string? Write(Exception? exception)
    {
        if (exception is null)
        {
            return null;
        }

        try
        {
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProductImporter", "logs");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, $"error-{DateTime.Now:yyyyMMdd}.log");
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {exception}{Environment.NewLine}{Environment.NewLine}");
            return path;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
