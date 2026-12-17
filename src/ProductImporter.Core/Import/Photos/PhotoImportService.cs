using ProductImporter.Core.Data;
using ProductImporter.Core.Photos;
using ProductImporter.Core.Xl;

namespace ProductImporter.Core.Import.Photos;

public sealed record PhotoImportSettings
{
    /// <summary>Delete existing photos of the products from the file before importing.</summary>
    public bool DeleteExistingPhotos { get; init; }
}

/// <summary>
/// Photo import: product code + URLs (or file paths) in columns Photo 1..N.
/// Photos are downloaded in parallel and saved in row order with the dbo.DodajZdjecieDoTowaru procedure (file bytes).
/// </summary>
public sealed class PhotoImportService : ImportServiceBase<ImportRow, PhotoImportService.Context>
{
    public const string ProductCode = "product_code";
    public const int MaxPhotos = 5;

    private static readonly IReadOnlyList<ImportField> FieldList = BuildFields();

    private readonly IXlApi _xl;
    private readonly ProductRepository _products;
    private readonly PhotoUploader _photos;
    private readonly PhotoRepository _photoRepository;

    public PhotoImportService(IXlApi xl, ProductRepository products, PhotoUploader photos, PhotoRepository photoRepository)
    {
        _xl = xl;
        _products = products;
        _photos = photos;
        _photoRepository = photoRepository;
    }

    public override IReadOnlyList<ImportField> Fields => FieldList;

    public PhotoImportSettings Settings { get; set; } = new();

    /// <summary>Key of the "Photo N" field.</summary>
    public static string PhotoKey(int number) => "photo_" + number;

    public override IReadOnlyList<string> ValidateMapping(ColumnMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var errors = base.ValidateMapping(map).ToList();
        if (!map.Has(PhotoKey(1)))
        {
            errors.Add("Map the \"Photo 1 (URL)\" column.");
        }

        return errors;
    }

    /// <summary>Number of products from the file that already have photos (for the prompt before importing).</summary>
    public async Task<int> CountProductsWithPhotosAsync(IReadOnlyList<ImportRow> rows, ColumnMap map, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(map);
        Dictionary<string, int> gids = await _products.GetIdsByCodeAsync(rows.Select(r => map.Code(r.Cells, ProductCode)), cancellationToken);
        return (await _photoRepository.GetProductsWithPhotosAsync(gids.Values, cancellationToken)).Count;
    }

    protected override async Task<Context> PrepareAsync(IReadOnlyList<ImportRow> rows, ColumnMap map, CancellationToken cancellationToken)
    {
        Dictionary<string, int> gids = await _products.GetIdsByCodeAsync(rows.Select(r => map.Code(r.Cells, ProductCode)), cancellationToken);
        return new Context(gids);
    }

    protected override RowOutcome ValidateRow(ImportRow row, ColumnMap map, Context context)
    {
        var outcome = new RowOutcome(row.Index);
        string code = map.Code(row.Cells, ProductCode);
        if (code.Length == 0)
        {
            outcome.Error("Missing product code");
        }
        else if (!context.ProductIds.ContainsKey(code))
        {
            outcome.Error($"Product {code} not found in the system");
        }

        List<Photo> photos = Photos(row, map).ToList();
        foreach (Photo photo in photos)
        {
            if (!ImageDownloader.TryValidateSource(photo.Source, out string error))
            {
                outcome.Error($"Photo {photo.Number}: {error}");
            }
        }

        if (!outcome.HasErrors && photos.Count == 0)
        {
            outcome.Skip("Missing photo address");
        }

        return outcome;
    }

    protected override async Task BeforeImportAsync(IReadOnlyList<ImportRow> rowsToImport, ColumnMap map, Context context, CancellationToken cancellationToken)
    {
        context.Downloads = _photos.CreatePrefetcher(rowsToImport.SelectMany(r => Photos(r, map)).Select(p => p.Source), cancellationToken);

        // only products from valid rows - an invalid row does not delete photos
        if (Settings.DeleteExistingPhotos)
        {
            await _photoRepository.DeletePhotosAsync(rowsToImport.Select(r => context.ProductIds[map.Code(r.Cells, ProductCode)]), cancellationToken);
        }
    }

    protected override async Task<RowOutcome> ImportRowAsync(ImportRow row, ColumnMap map, Context context, CancellationToken cancellationToken)
    {
        var outcome = new RowOutcome(row.Index);
        int gid = context.ProductIds[map.Code(row.Cells, ProductCode)];
        int saved = 0, existing = 0, failed = 0;

        foreach (Photo photo in Photos(row, map))
        {
            var targets = new PhotoTargets(row.Flag(photo.Key, PhotoFlags.B2B), row.Flag(photo.Key, PhotoFlags.Api));

            // the same address for this product appears more than once in the file - save it once
            if (!context.Imported.Add($"{gid}|{photo.Source}|{targets.ForB2B}|{targets.ForApi}"))
            {
                existing++;
                continue;
            }

            PhotoDownload download = context.Downloads is { } downloads
                ? await downloads.TakeAsync(photo.Source)
                : new PhotoDownload(null, "photo was not downloaded");

            PhotoSaveResult result = await _photos.SaveAsync(gid, download, targets, _xl.OperatorIdent, cancellationToken);
            switch (result.Status)
            {
                case PhotoSaveStatus.Saved:
                    saved++;
                    break;
                case PhotoSaveStatus.AlreadyExists:
                    existing++;
                    break;
                default:
                    failed++;
                    outcome.Warning($"Photo {photo.Number}: {result.Error}");
                    break;
            }
        }

        if (failed > 0 && saved == 0 && existing == 0)
        {
            return outcome.Error("No photo was saved");
        }

        if (saved == 0 && failed == 0)
        {
            return outcome.Skip("Product already has these photos");
        }

        return outcome.Info($"Photos added: {saved}" + (existing > 0 ? $", already existed: {existing}" : string.Empty));
    }

    private static IEnumerable<Photo> Photos(ImportRow row, ColumnMap map)
    {
        for (int i = 1; i <= MaxPhotos; i++)
        {
            string key = PhotoKey(i);
            string source = map.Text(row.Cells, key);
            if (source.Length > 0)
            {
                yield return new Photo(i, key, source);
            }
        }
    }

    private static List<ImportField> BuildFields()
    {
        var fields = new List<ImportField> { new(ProductCode, "Product code", IsRequired: true, Aliases: ["Kod", "Kod towaru", "kod_towaru", "Twr_Kod"]) };
        for (int i = 1; i <= MaxPhotos; i++)
        {
            string[] aliases = i == 1
                ? ["zdjecie_1", "zdjęcie 1", "Zdjęcie 1 (URL)", "URL zdjęcia", "URL", "Zdjęcie", "Zdjecie", "Link", "Adres zdjęcia", "Photo", "Photo URL", "Image", "Image URL", "Photo address"]
                : [$"zdjecie_{i}", $"zdjęcie {i}", $"Zdjęcie {i} (URL)", $"photo {i}", $"image {i}", $"url {i}"];
            fields.Add(new ImportField(PhotoKey(i), $"Photo {i} (URL)", RequiresKey: i > 1 ? PhotoKey(i - 1) : null, Aliases: aliases, Flags: PhotoFlags.All));
        }

        return fields;
    }

    private sealed record Photo(int Number, string Key, string Source);

    public sealed class Context
    {
        public Context(Dictionary<string, int> productIds)
        {
            ProductIds = productIds;
        }

        public Dictionary<string, int> ProductIds { get; }

        public PhotoPrefetcher? Downloads { get; set; }

        /// <summary>Photos saved in this run (product|address|flags).</summary>
        public HashSet<string> Imported { get; } = new(StringComparer.Ordinal);
    }
}
