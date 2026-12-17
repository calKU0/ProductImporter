using System.Text;

namespace ProductImporter.Core.Text;

/// <summary>Normalization of values read from a spreadsheet.</summary>
public static class TextCleaner
{
    /// <summary>
    /// Codes (product, supplier, OEM): removes control characters (e.g. \n, \t from Excel) and leading/trailing whitespace.
    /// </summary>
    public static string CleanCode(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        bool hasControl = false;
        foreach (char c in value)
        {
            if (char.IsControl(c))
            {
                hasControl = true;
                break;
            }
        }

        if (!hasControl)
        {
            return value.Trim();
        }

        var sb = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            if (!char.IsControl(c))
            {
                sb.Append(c);
            }
        }

        return sb.ToString().Trim();
    }

    /// <summary>Descriptive text: only trims whitespace (inner newlines are kept).</summary>
    public static string CleanText(string? value) => value?.Trim() ?? string.Empty;

    /// <summary>
    /// Key for comparing headers/field names: lowercase, without Polish diacritics, spaces, underscores or hyphens.
    /// </summary>
    public static string NormalizeKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string decomposed = value.Trim().ToLowerInvariant().Replace('ł', 'l').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (char.IsLetterOrDigit(c) && System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }
}
