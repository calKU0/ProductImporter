using System.IO;

namespace ProductImporter.App.Xl;

/// <summary>Makes the native cdn_api.dll library (XL installation) available to the cdn_api*.net.dll wrapper.</summary>
internal static class XlNativeLibrary
{
    private const string NativeDll = "cdn_api.dll";

    /// <summary>
    /// If cdn_api.dll is not reachable through PATH, prepends the XL directory to the process PATH
    /// (from configuration, or the newest "Comarch ERP XL*" installation in Program Files (x86)).
    /// </summary>
    public static void EnsureOnPath(string? configuredInstallPath)
    {
        string? directory = !string.IsNullOrWhiteSpace(configuredInstallPath) ? configuredInstallPath : null;
        if (directory is null && IsOnPath())
        {
            return;
        }

        directory ??= FindInstallation();
        if (directory is null || !File.Exists(Path.Combine(directory, NativeDll)))
        {
            return; // the error will be reported clearly at login
        }

        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        Environment.SetEnvironmentVariable("PATH", directory + Path.PathSeparator + path);
    }

    private static bool IsOnPath() =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(dir => File.Exists(Path.Combine(dir, NativeDll)));

    private static string? FindInstallation()
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!Directory.Exists(programFiles))
        {
            return null;
        }

        return Directory.EnumerateDirectories(programFiles, "Comarch ERP XL*")
            .Where(dir => File.Exists(Path.Combine(dir, NativeDll)))
            .OrderByDescending(dir => dir, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }
}
