using ProductImporter.Core.Data;
using ProductImporter.Core.Text;
using ProductImporter.Core.Xl;

namespace ProductImporter.Core.Import.Attributes;

/// <summary>
/// Product attribute import: new attributes are added through the XL API, existing ones are updated with SQL.
/// Empty cells are skipped - no attributes with an empty value are created.
/// </summary>
public sealed class AttributeImportService : ImportServiceBase<ImportRow, AttributeImportService.Context>
{
    public const string ProductCodeKey = "product_code";
    public const string AttributePrefix = "attribute:";

    /// <summary>Key prefix used by earlier versions (old mapping templates).</summary>
    private const string LegacyAttributePrefix = "atrybut:";

    private readonly IXlApi _xl;
    private readonly AttributeRepository _attributes;
    private readonly ProductRepository _products;
    private IReadOnlyList<ImportField> _fields = [];

    public AttributeImportService(IXlApi xl, AttributeRepository attributes, ProductRepository products)
    {
        _xl = xl;
        _attributes = attributes;
        _products = products;
    }

    public override IReadOnlyList<ImportField> Fields => _fields;

    public override async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> names = await _attributes.GetProductAttributeNamesAsync(cancellationToken);
        var fields = new List<ImportField> { new(ProductCodeKey, "Product code", IsRequired: true, Aliases: ["Kod", "Kod towaru", "kod_towaru", "Twr_Kod"]) };
        fields.AddRange(names.Select(n => new ImportField(AttributePrefix + n, n, Aliases: [ClassNameOf(n), LegacyAttributePrefix + n])));
        _fields = fields;
    }

    /// <summary>"Set\Class" -> "Class".</summary>
    public static string ClassNameOf(string attributeDisplayName)
    {
        ArgumentNullException.ThrowIfNull(attributeDisplayName);
        int separator = attributeDisplayName.IndexOf('\\', StringComparison.Ordinal);
        return separator < 0 ? attributeDisplayName : attributeDisplayName[(separator + 1)..];
    }

    public override IReadOnlyList<string> ValidateMapping(ColumnMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var errors = base.ValidateMapping(map).ToList();
        if (!map.Keys.Any(k => TryGetAttributeName(k, out _)))
        {
            errors.Add("No attribute column is mapped.");
        }

        return errors;
    }

    /// <summary>
    /// Normalizes and validates an attribute value. Returns null and an error message when the value is invalid.
    /// </summary>
    public static string? NormalizeValue(AttributeClass attributeClass, string raw, out string? error)
    {
        ArgumentNullException.ThrowIfNull(attributeClass);
        error = null;
        string value = raw.Trim();

        switch (attributeClass.Kind)
        {
            case AttributeKind.Flag:
                if (!ValueParser.TryParseBool(value, out bool flag))
                {
                    error = $"'{raw}' - expected TAK/NIE (YES/NO) or 1/0";
                    return null;
                }

                return flag ? "TAK" : "NIE";

            case AttributeKind.Number:
                if (!ValueParser.TryParseDecimal(value, out decimal number))
                {
                    error = $"'{raw}' is not a number";
                    return null;
                }

                value = ValueParser.ToInvariant(number); // numbers are stored with a dot in the XL database
                break;
        }

        // lists defined by an SQL query (e.g. AtK_Typ = 11) have no values in CDN.AtrybutyWartosci - they cannot be checked locally
        if (attributeClass.FromList && attributeClass.Kind != AttributeKind.Flag && attributeClass.AllowedValues.Count > 0)
        {
            if (!attributeClass.AllowedValues.TryGetValue(value, out string? listValue))
            {
                error = $"'{raw}' is not in the list of allowed values";
                return null;
            }

            value = listValue; // letter case as in the XL list
        }

        if (value.Length > 512)
        {
            error = "value longer than 512 characters";
            return null;
        }

        return value;
    }

    protected override async Task<Context> PrepareAsync(IReadOnlyList<ImportRow> rows, ColumnMap map, CancellationToken cancellationToken)
    {
        var columns = map.Entries
            .Where(e => TryGetAttributeName(e.Key, out _))
            .Select(e => new AttributeColumn(e.Value, ClassNameOf(TryGetAttributeName(e.Key, out string? name) ? name : e.Key)))
            .OrderBy(c => c.Column)
            .ToList();

        Dictionary<string, int> gids = await _products.GetIdsByCodeAsync(rows.Select(r => map.Code(r.Cells, ProductCodeKey)), cancellationToken);
        Dictionary<string, AttributeClass> classes = await _attributes.GetClassesAsync(columns.Select(c => c.ClassName), cancellationToken);
        Dictionary<long, string> existing = await _attributes.GetExistingValuesAsync(gids.Values, classes.Values.Select(c => c.Id), cancellationToken);
        return new Context(columns, gids, classes, existing);
    }

    protected override RowOutcome ValidateRow(ImportRow row, ColumnMap map, Context context)
    {
        var outcome = new RowOutcome(row.Index);
        string code = map.Code(row.Cells, ProductCodeKey);
        if (code.Length == 0)
        {
            return outcome.Error("Missing product code");
        }

        if (!context.ProductIds.ContainsKey(code))
        {
            return outcome.Error($"Product {code} not found in the system");
        }

        int filled = 0;
        foreach (AttributeColumn column in context.Columns)
        {
            string raw = Cell(row, column.Column);
            if (raw.Length == 0)
            {
                outcome.SetCell(column.Column, CellStatus.Skipped);
                continue;
            }

            filled++;
            if (!context.Classes.TryGetValue(column.ClassName, out AttributeClass? attributeClass))
            {
                outcome.SetCell(column.Column, CellStatus.Error);
                outcome.Warning($"{column.ClassName}: attribute class not found");
                continue;
            }

            if (NormalizeValue(attributeClass, raw, out string? error) is null)
            {
                outcome.SetCell(column.Column, CellStatus.Error);
                outcome.Warning($"{column.ClassName}: {error}");
                continue;
            }

            outcome.SetCell(column.Column, CellStatus.Ok);
        }

        if (filled == 0)
        {
            outcome.Skip("No attribute values (empty cells are skipped)");
        }

        return outcome;
    }

    protected override async Task<RowOutcome> ImportRowAsync(ImportRow row, ColumnMap map, Context context, CancellationToken cancellationToken)
    {
        var outcome = new RowOutcome(row.Index);
        int productGid = context.ProductIds[map.Code(row.Cells, ProductCodeKey)];
        int saved = 0, unchanged = 0, failed = 0;

        foreach (AttributeColumn column in context.Columns)
        {
            string raw = Cell(row, column.Column);
            if (raw.Length == 0)
            {
                outcome.SetCell(column.Column, CellStatus.Skipped); // empty cell - the attribute is not added
                continue;
            }

            if (!context.Classes.TryGetValue(column.ClassName, out AttributeClass? attributeClass)
                || NormalizeValue(attributeClass, raw, out _) is not string value)
            {
                failed++; // message added during validation
                outcome.SetCell(column.Column, CellStatus.Error);
                continue;
            }

            long key = Batching.Key(productGid, attributeClass.Id);
            if (context.ExistingValues.TryGetValue(key, out string? current))
            {
                if (string.Equals(current, value, StringComparison.Ordinal))
                {
                    unchanged++;
                    outcome.SetCell(column.Column, CellStatus.Skipped);
                    continue;
                }

                int updated = await _attributes.UpdateValueAsync(productGid, attributeClass.Id, value, cancellationToken);
                if (updated > 0)
                {
                    saved++;
                    context.ExistingValues[key] = value;
                    outcome.SetCell(column.Column, CellStatus.Ok);
                }
                else
                {
                    failed++;
                    outcome.SetCell(column.Column, CellStatus.Error);
                    outcome.Warning($"{column.ClassName}: attribute was not updated");
                }

                continue;
            }

            XlResult result = _xl.AddAttribute(productGid, attributeClass.Name, value);
            if (result.Success)
            {
                saved++;
                context.ExistingValues[key] = value; // the same product may appear in the file again
                outcome.SetCell(column.Column, CellStatus.Ok);
            }
            else
            {
                failed++;
                outcome.SetCell(column.Column, CellStatus.Error);
                outcome.Warning($"{column.ClassName}: {result}");
            }
        }

        if (saved == 0 && failed > 0)
        {
            outcome.Error("No attribute was saved");
        }
        else if (saved == 0)
        {
            outcome.Skip(unchanged > 0 ? "No changes - values are already in XL" : "No values to save");
        }
        else
        {
            outcome.Info($"Saved: {saved}" + (unchanged > 0 ? $", unchanged: {unchanged}" : string.Empty));
        }

        return outcome;
    }

    /// <summary>Extracts the attribute name from a field key (accepts both the current and the legacy prefix).</summary>
    private static bool TryGetAttributeName(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? name)
    {
        if (key.StartsWith(AttributePrefix, StringComparison.Ordinal))
        {
            name = key[AttributePrefix.Length..];
            return true;
        }

        if (key.StartsWith(LegacyAttributePrefix, StringComparison.Ordinal))
        {
            name = key[LegacyAttributePrefix.Length..];
            return true;
        }

        name = null;
        return false;
    }

    private static string Cell(ImportRow row, int column) => column < row.Cells.Length ? row.Cells[column].Trim() : string.Empty;

    public sealed record AttributeColumn(int Column, string ClassName);

    public sealed class Context
    {
        public Context(IReadOnlyList<AttributeColumn> columns, Dictionary<string, int> productIds, Dictionary<string, AttributeClass> classes, Dictionary<long, string> existingValues)
        {
            Columns = columns;
            ProductIds = productIds;
            Classes = classes;
            ExistingValues = existingValues;
        }

        public IReadOnlyList<AttributeColumn> Columns { get; }

        public Dictionary<string, int> ProductIds { get; }

        public Dictionary<string, AttributeClass> Classes { get; }

        public Dictionary<long, string> ExistingValues { get; }
    }
}
