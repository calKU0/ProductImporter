using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProductImporter.Core.Import;

/// <summary>
/// Column mapping template. Format v2: column number (1-based) -> field key.
/// Also loads old templates from the WinForms version ({"combo1": "Kod", ..., "BtnGrupa": "..."}).
/// </summary>
public sealed class MappingTemplate
{
    private const string LegacyGroupDefault = "Grupa towarowa";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public int Version { get; set; } = 2;

    /// <summary>Import type (e.g. "cards"), informational only.</summary>
    public string? Import { get; set; }

    /// <summary>Column number (1-based) -> field key or (old templates) field name.</summary>
    public Dictionary<int, string> Columns { get; set; } = [];

    /// <summary>Product group for all rows (card import).</summary>
    public string? GroupPath { get; set; }

    public static MappingTemplate Load(string path)
    {
        string json = File.ReadAllText(path);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("version", out _))
        {
            return JsonSerializer.Deserialize<MappingTemplate>(json, JsonOptions) ?? new MappingTemplate();
        }

        // legacy format: {"combo1":"Kod","combo2":null,...,"BtnGrupa":"..."}
        var legacy = new MappingTemplate { Version = 1 };
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            string value = property.Value.GetString() ?? string.Empty;
            if (property.Name.StartsWith("combo", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(property.Name.AsSpan(5), out int column)
                && value.Length > 0)
            {
                legacy.Columns[column] = value;
            }
            else if (property.Name == "BtnGrupa" && value.Length > 0 && value != LegacyGroupDefault)
            {
                legacy.GroupPath = value;
            }
        }

        return legacy;
    }

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
}
