using ProductImporter.Core.Text;

namespace ProductImporter.Core.Import;

/// <summary>Assignment of fields (by key) to sheet column indexes.</summary>
public sealed class ColumnMap
{
    private readonly Dictionary<string, int> _columnByKey;

    public ColumnMap(IEnumerable<KeyValuePair<string, int>> mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        _columnByKey = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, int> pair in mapping)
        {
            if (string.IsNullOrEmpty(pair.Key))
            {
                continue;
            }

            if (!_columnByKey.TryAdd(pair.Key, pair.Value))
            {
                throw new ArgumentException($"Field '{pair.Key}' is assigned to more than one column.", nameof(mapping));
            }
        }
    }

    public IReadOnlyCollection<string> Keys => _columnByKey.Keys;

    public IEnumerable<KeyValuePair<string, int>> Entries => _columnByKey;

    public bool Has(string key) => _columnByKey.ContainsKey(key);

    public int? ColumnOf(string key) => _columnByKey.TryGetValue(key, out int index) ? index : null;

    /// <summary>Field value (trimmed). Empty string when the field is not mapped or the cell is empty.</summary>
    public string Text(string[] cells, string key)
    {
        ArgumentNullException.ThrowIfNull(cells);
        return _columnByKey.TryGetValue(key, out int index) && index < cells.Length ? TextCleaner.CleanText(cells[index]) : string.Empty;
    }

    /// <summary>Field value as a code (without control characters).</summary>
    public string Code(string[] cells, string key)
    {
        ArgumentNullException.ThrowIfNull(cells);
        return _columnByKey.TryGetValue(key, out int index) && index < cells.Length ? TextCleaner.CleanCode(cells[index]) : string.Empty;
    }
}
