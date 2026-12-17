using ProductImporter.Core.Text;

namespace ProductImporter.Core.Import;

/// <summary>
/// Target field the user can map to a sheet column.
/// </summary>
/// <param name="Key">Stable identifier (stored in templates).</param>
/// <param name="DisplayName">Name shown in the UI.</param>
/// <param name="RequiresKey">Field available only once the field with this key is mapped to another column (e.g. Photo 2 after Photo 1).</param>
/// <param name="Aliases">Alternative names - automatic header mapping and compatibility with old templates.</param>
/// <param name="IsRequired">Required field.</param>
/// <param name="Flags">Checkboxes shown in the grid next to the column with this field (e.g. photo: B2B / API).</param>
public sealed record ImportField(
    string Key,
    string DisplayName,
    string? RequiresKey = null,
    IReadOnlyList<string>? Aliases = null,
    bool IsRequired = false,
    IReadOnlyList<FieldFlag>? Flags = null)
{
    public static readonly ImportField None = new(string.Empty, "— skip column —");

    public bool IsNone => Key.Length == 0;

    /// <summary>Whether the column header (or a name from an old template) matches this field.</summary>
    public bool Matches(string? header)
    {
        string normalized = TextCleaner.NormalizeKey(header);
        if (normalized.Length == 0 || IsNone)
        {
            return false;
        }

        if (normalized == TextCleaner.NormalizeKey(Key) || normalized == TextCleaner.NormalizeKey(DisplayName))
        {
            return true;
        }

        return Aliases?.Any(a => TextCleaner.NormalizeKey(a) == normalized) == true;
    }

    public override string ToString() => DisplayName;
}

/// <summary>Per-row flag (checkbox) attached to the column with a field.</summary>
/// <param name="Key">Flag key (unique within the field).</param>
/// <param name="Label">Header of the checkbox column.</param>
/// <param name="DefaultValue">Initial value in rows.</param>
/// <param name="ToolTip">Tooltip text.</param>
public sealed record FieldFlag(string Key, string Label, bool DefaultValue = false, string? ToolTip = null)
{
    /// <summary>Flag key within a row: field + flag (no special characters - used in the WPF binding path).</summary>
    public static string RowKey(string fieldKey, string flagKey) => fieldKey + "__" + flagKey;
}

/// <summary>Photo flags - where the photo should be visible (procedure dbo.DodajZdjecieDoTowaru).</summary>
public static class PhotoFlags
{
    public static readonly FieldFlag B2B = new("b2b", "B2B", true, "Photo visible in B2B (DAB_PKPrawa = 1)");

    public static readonly FieldFlag Api = new("api", "API", true, "Photo exposed through the API (DAB_eSklep = 1)");

    public static readonly IReadOnlyList<FieldFlag> All = [B2B, Api];
}
