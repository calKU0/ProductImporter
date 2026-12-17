using ProductImporter.Core.Data;

namespace ProductImporter.Core.Import.Oem;

/// <summary>OEM code import (dbo.TwrKodyOem). The product is identified by product code or supplier code.</summary>
public sealed class OemImportService : ImportServiceBase<ImportRow, OemImportService.Context>
{
    public const string ProductCode = "product_code";
    public const string SupplierCode = "supplier_code";
    public const string Producer = "producer";
    public const string OemCode = "oem";

    /// <summary>Checkboxes next to the OEM column.</summary>
    public static readonly FieldFlag ShowInB2B = new("show_b2b", "Show B2B", false, "OEM code visible in B2B (TKO_PokazB2B)");

    public static readonly FieldFlag SearchInB2B = new("search_b2b", "Search B2B", false, "Searching by OEM code in B2B (TKO_SzukajB2B)");

    private const int MaxOemLength = 50; // TKO_Oem varchar(50)

    private static readonly IReadOnlyList<ImportField> FieldList =
    [
        new(ProductCode, "Product code", Aliases: ["Kod", "Kod towaru", "kod_towaru", "Twr_Kod"]),
        new(SupplierCode, "Supplier code", Aliases: ["Kod dostawcy", "kod_dostawcy", "Dostawca kod towaru", "Supplier product code"]),
        new(Producer, "Producer", Aliases: ["Producent", "producent", "Kontrahent", "Dostawca", "Contractor"]),
        new(OemCode, "OEM", IsRequired: true, Aliases: ["Kod OEM", "Numer OEM", "OEM code", "OEM number"], Flags: [ShowInB2B, SearchInB2B]),
    ];

    private readonly OemRepository _oem;
    private readonly ProductRepository _products;
    private readonly ContractorRepository _contractors;

    public OemImportService(OemRepository oem, ProductRepository products, ContractorRepository contractors)
    {
        _oem = oem;
        _products = products;
        _contractors = contractors;
    }

    public override IReadOnlyList<ImportField> Fields => FieldList;

    public override IReadOnlyList<string> ValidateMapping(ColumnMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var errors = base.ValidateMapping(map).ToList();
        if (!map.Has(ProductCode) && !map.Has(SupplierCode))
        {
            errors.Add("Map the \"Product code\" or \"Supplier code\" column.");
        }

        return errors;
    }

    protected override async Task<Context> PrepareAsync(IReadOnlyList<ImportRow> rows, ColumnMap map, CancellationToken cancellationToken)
    {
        Dictionary<string, int> byCode = await _products.GetIdsByCodeAsync(rows.Select(r => map.Code(r.Cells, ProductCode)), cancellationToken);
        Dictionary<string, List<int>> bySupplierCode = await _products.GetIdsBySupplierCodeAsync(rows.Select(r => map.Code(r.Cells, SupplierCode)), cancellationToken);
        Dictionary<string, List<int>> producers = await _contractors.GetIdsByNameAsync(rows.Select(r => map.Text(r.Cells, Producer)), cancellationToken);
        IReadOnlyList<OemLink> existing = await _oem.GetByOemCodesAsync(rows.Select(r => map.Code(r.Cells, OemCode)), cancellationToken);
        return new Context(byCode, bySupplierCode, producers, existing);
    }

    protected override RowOutcome ValidateRow(ImportRow row, ColumnMap map, Context context)
    {
        var outcome = new RowOutcome(row.Index);
        Resolve(row, map, context, outcome);
        return outcome;
    }

    protected override async Task<RowOutcome> ImportRowAsync(ImportRow row, ColumnMap map, Context context, CancellationToken cancellationToken)
    {
        var outcome = new RowOutcome(row.Index);
        ResolvedRow? resolved = Resolve(row, map, context, outcome, registerInFile: false);
        if (resolved is null)
        {
            return outcome;
        }

        await _oem.InsertAsync(resolved.Link, resolved.ShowInB2B, resolved.SearchInB2B, cancellationToken);
        context.Add(resolved.Link);
        return outcome.Info("OEM code added");
    }

    /// <summary>Resolves the product, producer and B2B flags; appends errors/warnings. Null when the row cannot be imported.</summary>
    private static ResolvedRow? Resolve(ImportRow row, ColumnMap map, Context context, RowOutcome outcome, bool registerInFile = true)
    {
        string oem = map.Code(row.Cells, OemCode);
        if (oem.Length == 0)
        {
            outcome.Error("Missing OEM code");
        }
        else if (oem.Length > MaxOemLength)
        {
            outcome.Error($"OEM code longer than {MaxOemLength} characters");
        }

        int? productGid = ResolveProduct(row, map, context, outcome);
        int? producerGid = ResolveProducer(row, map, context, outcome);
        bool show = row.Flag(OemCode, ShowInB2B);
        bool search = row.Flag(OemCode, SearchInB2B);

        if (outcome.HasErrors || productGid is not int gid)
        {
            return null;
        }

        var link = new OemLink(gid, producerGid, oem);
        IReadOnlyList<OemLink> existing = context.LinksFor(oem);
        if (existing.Any(e => e.ProductGid == gid && e.ProducerGid == producerGid))
        {
            outcome.Skip("OEM code is already assigned to this product and producer");
            return null;
        }

        if (registerInFile && !context.SeenInFile.Add($"{gid}|{producerGid}|{oem.ToUpperInvariant()}"))
        {
            outcome.Skip("The same OEM code is repeated in the file");
            return null;
        }

        if (existing.Any(e => e.ProductGid == gid))
        {
            outcome.Warning("This OEM code is already assigned to this product (different producer)");
        }

        if (producerGid is not null && existing.Any(e => e.ProductGid != gid && e.ProducerGid == producerGid))
        {
            outcome.Warning("The producer already has this OEM code on another product");
        }

        return new ResolvedRow(link, show, search);
    }

    private static int? ResolveProduct(ImportRow row, ColumnMap map, Context context, RowOutcome outcome)
    {
        string supplierCode = map.Code(row.Cells, SupplierCode);
        if (supplierCode.Length > 0)
        {
            if (!context.BySupplierCode.TryGetValue(supplierCode, out List<int>? gids) || gids.Count == 0)
            {
                outcome.Error($"No product with supplier code {supplierCode}");
                return null;
            }

            if (gids.Distinct().Count() > 1)
            {
                outcome.Error($"Supplier code {supplierCode} is used by {gids.Distinct().Count()} products - use the product code");
                return null;
            }

            return gids[0];
        }

        string code = map.Code(row.Cells, ProductCode);
        if (code.Length == 0)
        {
            outcome.Error("Missing product code / supplier code");
            return null;
        }

        if (!context.ByCode.TryGetValue(code, out int gid))
        {
            outcome.Error($"Product {code} not found in the database");
            return null;
        }

        return gid;
    }

    private static int? ResolveProducer(ImportRow row, ColumnMap map, Context context, RowOutcome outcome)
    {
        string name = map.Text(row.Cells, Producer);
        if (name.Length == 0)
        {
            return null;
        }

        if (!context.Producers.TryGetValue(name, out List<int>? gids) || gids.Count == 0)
        {
            outcome.Error($"Contractor '{name}' not found in the database");
            return null;
        }

        if (gids.Count > 1)
        {
            outcome.Error($"Contractor name '{name}' is ambiguous ({gids.Count} contractors)");
            return null;
        }

        return gids[0];
    }


    private sealed record ResolvedRow(OemLink Link, bool ShowInB2B, bool SearchInB2B);

    public sealed class Context
    {
        public Context(Dictionary<string, int> byCode, Dictionary<string, List<int>> bySupplierCode, Dictionary<string, List<int>> producers, IEnumerable<OemLink> existing)
        {
            ByCode = byCode;
            BySupplierCode = bySupplierCode;
            Producers = producers;
            foreach (OemLink link in existing)
            {
                Add(link);
            }
        }

        public Dictionary<string, int> ByCode { get; }

        public Dictionary<string, List<int>> BySupplierCode { get; }

        public Dictionary<string, List<int>> Producers { get; }

        public Dictionary<string, List<OemLink>> ExistingByOem { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> SeenInFile { get; } = new(StringComparer.Ordinal);

        public IReadOnlyList<OemLink> LinksFor(string oem) => ExistingByOem.TryGetValue(oem, out List<OemLink>? links) ? links : [];

        public void Add(OemLink link)
        {
            ArgumentNullException.ThrowIfNull(link);
            if (!ExistingByOem.TryGetValue(link.Oem, out List<OemLink>? links))
            {
                ExistingByOem[link.Oem] = links = [];
            }

            links.Add(link);
        }
    }
}
