using System.Text;

namespace ProductImporter.Core.Text;

/// <summary>
/// XL text columns (e.g. CDN.Tlumaczenia.TLM_Tekst) are varchar with the Polish_CI_AS collation (cp1250).
/// XL stores text in them using the code page of the given language, while SQL Server interprets the bytes as cp1250
/// (e.g. Ukrainian Cyrillic stored as cp1251 bytes). This class reproduces that behavior.
/// </summary>
public static class XlTextEncoding
{
    public const int DatabaseCodePage = 1250;

    private static readonly Dictionary<string, int> CodePageByLanguage = new(StringComparer.OrdinalIgnoreCase)
    {
        // Cyrillic
        ["ru"] = 1251, ["uk"] = 1251, ["bg"] = 1251, ["be"] = 1251, ["sr"] = 1251, ["mk"] = 1251,
        // Western Europe
        ["en"] = 1252, ["de"] = 1252, ["fr"] = 1252, ["es"] = 1252, ["it"] = 1252, ["nl"] = 1252,
        ["pt"] = 1252, ["da"] = 1252, ["sv"] = 1252, ["no"] = 1252, ["nb"] = 1252, ["fi"] = 1252,
        // Central Europe - same code page as the database
        ["pl"] = 1250, ["cs"] = 1250, ["sk"] = 1250, ["hu"] = 1250, ["ro"] = 1250, ["hr"] = 1250, ["sl"] = 1250,
        // Baltic countries
        ["lt"] = 1257, ["lv"] = 1257, ["et"] = 1257,
        ["el"] = 1253, ["tr"] = 1254,
    };

    static XlTextEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>Code page for a culture in the "uk-UA" format or a "uk" code. Unknown cultures get the database code page.</summary>
    public static int CodePageForCulture(string? culture)
    {
        if (string.IsNullOrWhiteSpace(culture))
        {
            return DatabaseCodePage;
        }

        string language = culture.Split('-', '_')[0].Trim();
        return CodePageByLanguage.TryGetValue(language, out int cp) ? cp : DatabaseCodePage;
    }

    /// <summary>
    /// Returns text that, once stored in a cp1250 varchar column, yields the bytes of the text in code page <paramref name="codePage"/>.
    /// </summary>
    public static string EncodeForDatabase(string text, int codePage)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (codePage == DatabaseCodePage || text.Length == 0)
        {
            return text;
        }

        byte[] bytes = Encoding.GetEncoding(codePage).GetBytes(text);
        return Encoding.GetEncoding(DatabaseCodePage).GetString(bytes);
    }

    /// <summary>Whether all characters of the text can be represented in the given code page (without being replaced by '?').</summary>
    public static bool CanEncode(string text, int codePage)
    {
        ArgumentNullException.ThrowIfNull(text);
        var encoding = Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        try
        {
            encoding.GetByteCount(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>Inverse of <see cref="EncodeForDatabase"/> (e.g. for previews).</summary>
    public static string DecodeFromDatabase(string text, int codePage)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (codePage == DatabaseCodePage || text.Length == 0)
        {
            return text;
        }

        byte[] bytes = Encoding.GetEncoding(DatabaseCodePage).GetBytes(text);
        return Encoding.GetEncoding(codePage).GetString(bytes);
    }
}
