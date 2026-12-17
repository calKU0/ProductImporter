using System.Globalization;

namespace ProductImporter.Core.Text;

/// <summary>Parses numeric and boolean values regardless of the decimal separator.</summary>
public static class ValueParser
{
    private static readonly HashSet<string> TrueValues = new(StringComparer.OrdinalIgnoreCase) { "1", "tak", "t", "true", "prawda", "x", "yes", "y" };
    private static readonly HashSet<string> FalseValues = new(StringComparer.OrdinalIgnoreCase) { "0", "nie", "n", "false", "fałsz", "falsz", "no" };

    /// <summary>Accepts "12,5", "12.5", "1 234,5" (spaces/non-breaking spaces as thousands separator).</summary>
    public static bool TryParseDecimal(string? text, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string normalized = text.Trim().Replace(" ", string.Empty).Replace(" ", string.Empty).Replace(',', '.');
        if (normalized.Count(c => c == '.') > 1)
        {
            return false;
        }

        return decimal.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    public static bool TryParseInt(string? text, out int value)
    {
        value = 0;
        if (!TryParseDecimal(text, out decimal d) || d != decimal.Truncate(d) || d < int.MinValue || d > int.MaxValue)
        {
            return false;
        }

        value = (int)d;
        return true;
    }

    public static bool TryParseBool(string? text, out bool value)
    {
        value = false;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string t = text.Trim();
        if (TrueValues.Contains(t))
        {
            value = true;
            return true;
        }

        return FalseValues.Contains(t);
    }

    /// <summary>Number format stored in the XL database (decimal point, no trailing zeros).</summary>
    public static string ToInvariant(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
}
