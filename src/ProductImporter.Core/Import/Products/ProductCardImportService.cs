using ProductImporter.Core.Data;
using ProductImporter.Core.Photos;
using ProductImporter.Core.Text;
using ProductImporter.Core.Xl;
using F = ProductImporter.Core.Import.Products.ProductCardFields;

namespace ProductImporter.Core.Import.Products;

/// <summary>Product card import row: sheet cells + per-row settings from the grid.</summary>
public sealed record ProductCardRow(int Index, int RowNumber, string[] Cells) : ImportRow(Index, RowNumber, Cells)
{
    /// <summary>Product group path (XLTowarInfo.TwrGrupa).</summary>
    public string? GroupPath { get; init; }

    public bool EShop { get; init; }

    /// <summary>"PK" - product in the price list (Twr_WCenniku).</summary>
    public bool InPriceList { get; init; }

    public bool GenerateEan { get; init; }
}

/// <summary>Settings for a product card import run.</summary>
public sealed record ProductCardSettings
{
    /// <summary>Supplier (contractor) for the "Supplier ..." data. Null - none selected.</summary>
    public int? SupplierGid { get; init; }

    public int SupplierGidTyp { get; init; } = 32;

}

/// <summary>
/// Product card import: creates the card through the XL API, adds the supplier and prices (API),
/// and writes the remaining fields, descriptions, name translations and photos with SQL.
/// </summary>
public sealed class ProductCardImportService : ImportServiceBase<ProductCardRow, ProductCardImportService.Context>
{
    private const decimal MaxWeight = 999_999.999m;  // Twr_Waga decimal(9,3)
    private const decimal MaxVolume = 99_999.99m;    // Twr_ObjetoscL decimal(7,2)

    private static readonly (string Key, int MaxLength, string Name)[] LengthLimits =
    [
        (F.Code, 40, "Code"),
        (F.Name, 255, "Name"),
        (F.Name1, 255, "Name1"),
        (F.Ean, 40, "EAN"),
        (F.Pcn, 10, "PCN"),
        (F.CountryOfOrigin, 2, "Country of origin"),
        (F.Certificate, 60, "Certificate"),
        (F.ShortDescription, 500, "Short description"),
        (F.MetaDescription, 320, "Meta description"),
        (F.TechnicalParameters, 500, "Technical parameters"),
        (F.VolumeUnit, 5, "Volume unit"),
        (F.SupplierCode, 40, "Supplier product code"),
        (F.SupplierExtraCode, 40, "Supplier additional code"),
    ];

    private readonly IXlApi _xl;
    private readonly ProductRepository _products;
    private readonly LanguageRepository _languages;
    private readonly PhotoUploader _photos;
    private IReadOnlyList<ImportField> _fields = F.Build();
    private Dictionary<string, XlLanguage> _resolvedLanguages = new(StringComparer.OrdinalIgnoreCase);

    public ProductCardImportService(IXlApi xl, ProductRepository products, LanguageRepository languages, PhotoUploader photos)
    {
        _xl = xl;
        _products = products;
        _languages = languages;
        _photos = photos;
    }

    public override IReadOnlyList<ImportField> Fields => _fields;

    public ProductCardSettings Settings { get; set; } = new();

    /// <summary>Translation languages (code -> XL language) found in the dictionary.</summary>
    public IReadOnlyDictionary<string, XlLanguage> ResolvedLanguages => _resolvedLanguages;

    public override async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<XlLanguage> languages = await _languages.GetLanguagesAsync(cancellationToken);
        _resolvedLanguages = ResolveLanguages(languages);

        // translations only for languages defined in XL - the others cannot be selected
        var unavailable = F.Languages.Where(l => !_resolvedLanguages.ContainsKey(l.Code)).Select(l => l.FieldKey).ToHashSet(StringComparer.Ordinal);
        _fields = F.Build().Where(f => !unavailable.Contains(f.Key)).ToList();
    }

    /// <summary>Matches the program's languages to the XL "Languages" dictionary by culture (SLW_WartoscS1), then by name.</summary>
    public static Dictionary<string, XlLanguage> ResolveLanguages(IReadOnlyList<XlLanguage> xlLanguages)
    {
        ArgumentNullException.ThrowIfNull(xlLanguages);
        var result = new Dictionary<string, XlLanguage>(StringComparer.OrdinalIgnoreCase);
        foreach (TranslationLanguage language in F.Languages)
        {
            XlLanguage? match = null;
            foreach (string culture in language.PreferredCultures)
            {
                match = xlLanguages.FirstOrDefault(l => l.Culture.Equals(culture, StringComparison.OrdinalIgnoreCase))
                        ?? (culture.Contains('-') ? null : xlLanguages.FirstOrDefault(l => l.Culture.StartsWith(culture + "-", StringComparison.OrdinalIgnoreCase)));
                if (match is not null)
                {
                    break;
                }
            }

            match ??= xlLanguages.FirstOrDefault(l => TextCleaner.NormalizeKey(l.Name) == TextCleaner.NormalizeKey(language.Label));
            if (match is not null)
            {
                result[language.Code] = match;
            }
        }

        return result;
    }

    public override IReadOnlyList<string> ValidateMapping(ColumnMap map)
    {
        var errors = base.ValidateMapping(map).ToList();

        foreach (TranslationLanguage language in F.Languages.Where(l => map.Has(l.FieldKey) && !_resolvedLanguages.ContainsKey(l.Code)))
        {
            errors.Add($"Language {language.Code.ToUpperInvariant()} ({language.Label}) does not exist in the XL \"Languages\" dictionary - add it in XL or unmap the column.");
        }

        if (Settings.SupplierGid is null && F.SupplierFields.Any(map.Has))
        {
            errors.Add("Supplier columns are mapped - select a contractor (supplier).");
        }

        return errors;
    }

    protected override async Task<Context> PrepareAsync(IReadOnlyList<ProductCardRow> rows, ColumnMap map, CancellationToken cancellationToken)
    {
        Dictionary<string, int> existing = await _products.GetIdsByCodeAsync(rows.Select(r => map.Code(r.Cells, F.Code)), cancellationToken);
        Dictionary<string, List<string>> supplierCodes = map.Has(F.SupplierCode)
            ? await _products.GetProductsUsingSupplierCodesAsync(rows.Select(r => map.Code(r.Cells, F.SupplierCode)), cancellationToken)
            : new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        return new Context(existing, supplierCodes, FindDuplicates(rows, r => map.Code(r.Cells, F.Code)));
    }

    protected override RowOutcome ValidateRow(ProductCardRow row, ColumnMap map, Context context)
    {
        var outcome = new RowOutcome(row.Index);
        string code = map.Code(row.Cells, F.Code);

        if (code.Length == 0)
        {
            outcome.Error("Missing product code");
        }
        else if (context.ExistingCodes.ContainsKey(code))
        {
            outcome.Error($"Product {code} already exists");
        }
        else if (context.DuplicateRows.Contains(row.Index))
        {
            outcome.Error($"Code {code} is repeated in the file");
        }

        if (map.Text(row.Cells, F.Name).Length == 0)
        {
            outcome.Error("Missing product name");
        }

        foreach ((string key, int maxLength, string name) in LengthLimits)
        {
            string value = map.Text(row.Cells, key);
            if (value.Length > maxLength)
            {
                outcome.Error($"{name}: max {maxLength} characters (got {value.Length})");
            }
        }

        string supplierCode = map.Code(row.Cells, F.SupplierCode);
        if (supplierCode.Length > 0 && context.SupplierCodeUsage.TryGetValue(supplierCode, out List<string>? usedBy))
        {
            outcome.Error($"Supplier code {supplierCode} already exists on product {string.Join(", ", usedBy.Distinct())}");
        }

        CheckDecimal(map, row, F.Weight, "Weight", outcome, 0, MaxWeight);
        CheckDecimal(map, row, F.Volume, "Volume", outcome, 0, MaxVolume);
        CheckDecimal(map, row, F.SupplierPrice, "Supplier price", outcome, 0, decimal.MaxValue);
        CheckDecimal(map, row, F.SupplierEoq, "Supplier EOQ", outcome, 0, decimal.MaxValue);
        CheckDecimal(map, row, F.SupplierOrderMultiple, "Supplier order multiple", outcome, 0, decimal.MaxValue);
        foreach (KeyValuePair<string, (int Number, string Name, string LegacyKey)> price in F.Prices)
        {
            CheckDecimal(map, row, price.Key, "Price " + price.Value.Name, outcome, 0, decimal.MaxValue);
        }

        string deliveryDays = map.Text(row.Cells, F.SupplierLeadTime);
        if (deliveryDays.Length > 0 && !ValueParser.TryParseInt(deliveryDays, out _))
        {
            outcome.Error($"Supplier lead time: '{deliveryDays}' is not an integer");
        }

        string proposed = map.Text(row.Cells, F.SupplierPreferred);
        if (proposed.Length > 0 && !TryParseFlag(proposed, out _))
        {
            outcome.Error($"Preferred supplier: '{proposed}' - expected 0/1 or TAK/NIE (YES/NO)");
        }

        string country = map.Text(row.Cells, F.CountryOfOrigin);
        if (country.Length is > 0 and < 2)
        {
            outcome.Warning("Country of origin should be a 2-letter ISO code (e.g. PL)");
        }

        foreach (TranslationLanguage language in F.Languages)
        {
            string text = map.Text(row.Cells, language.FieldKey);
            if (text.Length == 0 || !_resolvedLanguages.TryGetValue(language.Code, out XlLanguage? xlLanguage))
            {
                continue;
            }

            if (text.Length > 2048)
            {
                outcome.Error($"Translation {language.Code.ToUpperInvariant()}: max 2048 characters");
            }

            int codePage = XlTextEncoding.CodePageForCulture(xlLanguage.Culture);
            if (!XlTextEncoding.CanEncode(text, codePage))
            {
                outcome.Warning($"Translation {language.Code.ToUpperInvariant()}: characters outside code page {codePage} will be replaced with '?'");
            }
        }

        foreach (string url in PhotoSources(row, map))
        {
            if (!ImageDownloader.TryValidateSource(url, out string error))
            {
                outcome.Error("Photo: " + error);
            }
        }

        return outcome;
    }

    protected override Task BeforeImportAsync(IReadOnlyList<ProductCardRow> rowsToImport, ColumnMap map, Context context, CancellationToken cancellationToken)
    {
        // photos are downloaded in parallel in the background while cards are being created
        context.Downloads = _photos.CreatePrefetcher(rowsToImport.SelectMany(r => PhotoSources(r, map)), cancellationToken);
        return Task.CompletedTask;
    }

    protected override async Task<RowOutcome> ImportRowAsync(ProductCardRow row, ColumnMap map, Context context, CancellationToken cancellationToken)
    {
        var outcome = new RowOutcome(row.Index);
        string code = map.Code(row.Cells, F.Code);

        // 1. product card (XL API)
        var product = new NewProduct(code, map.Text(row.Cells, F.Name))
        {
            Description = NullIfEmpty(map.Text(row.Cells, F.Description)),
            GroupPath = string.IsNullOrWhiteSpace(row.GroupPath) ? null : row.GroupPath,
            Symbol = NullIfEmpty(map.Text(row.Cells, F.Symbol)),
            Ean = NullIfEmpty(map.Code(row.Cells, F.Ean)),
        };

        if (product.Ean is null && row.GenerateEan)
        {
            product = product with { Ean = _xl.GenerateEan() };
            if (product.Ean is null)
            {
                outcome.Warning("Failed to generate EAN");
            }
        }

        XlResult created = _xl.CreateProduct(product, out CreatedProduct gid);
        if (!created.Success)
        {
            return outcome.Error("Card was not created: " + created);
        }

        context.ExistingCodes[code] = gid.GidNumber; // the next occurrence of the code = duplicate
        outcome.Info($"Card created (GID {gid.GidNumber})");

        // 2. supplier (XL API)
        string supplierCode = map.Code(row.Cells, F.SupplierCode);
        if (supplierCode.Length > 0 && Settings.SupplierGid is int supplierGid)
        {
            XlResult supplier = _xl.AddSupplier(new SupplierLink
            {
                ProductGidTyp = gid.GidType,
                ProductGid = gid.GidNumber,
                SupplierGidTyp = Settings.SupplierGidTyp,
                SupplierGid = supplierGid,
                SupplierProductCode = supplierCode,
                AdditionalCode = NullIfEmpty(map.Code(row.Cells, F.SupplierExtraCode)),
                Price = map.Text(row.Cells, F.SupplierPrice),
                Currency = map.Text(row.Cells, F.SupplierCurrency),
                Notes = map.Text(row.Cells, F.SupplierNotes),
                DeliveryDays = ValueParser.TryParseInt(map.Text(row.Cells, F.SupplierLeadTime), out int days) ? days : 0,
                Proposed = TryParseFlag(map.Text(row.Cells, F.SupplierPreferred), out int proposed) ? proposed : 0,
                Eoq = map.Text(row.Cells, F.SupplierEoq),
                OrderMultiple = map.Text(row.Cells, F.SupplierOrderMultiple),
            });
            if (!supplier.Success)
            {
                outcome.Warning("Supplier: " + supplier);
            }
        }

        // 3. prices (XL API)
        foreach (KeyValuePair<string, (int Number, string Name, string LegacyKey)> price in F.Prices)
        {
            string value = map.Text(row.Cells, price.Key);
            if (value.Length == 0)
            {
                continue;
            }

            XlResult result = _xl.SetPrice(code, price.Value.Number, value);
            if (!result.Success)
            {
                outcome.Warning($"Price {price.Value.Name}: {result}");
            }
        }

        // 4. remaining card fields - a single UPDATE
        await RunStepAsync(outcome, "Card fields", () => _products.UpdateFieldsAsync(gid.GidNumber, BuildFieldUpdate(row, map), cancellationToken));

        // 5. descriptions for the application
        var descriptions = new ProductDescriptions(
            NullIfEmpty(map.Text(row.Cells, F.ShortDescription)),
            NullIfEmpty(map.Text(row.Cells, F.MetaDescription)),
            NullIfEmpty(map.Text(row.Cells, F.TechnicalParameters)));
        await RunStepAsync(outcome, "Descriptions", () => _products.UpsertDescriptionsAsync(gid.GidNumber, descriptions, cancellationToken));

        // 6. name translations
        List<NameTranslation> translations = BuildTranslations(row, map);
        await RunStepAsync(outcome, "Translations", () => _products.UpsertNameTranslationsAsync(gid.GidNumber, translations, cancellationToken));

        // 7. photos
        for (int photoNumber = 1; photoNumber <= F.MaxPhotos; photoNumber++)
        {
            string photoKey = F.PhotoKey(photoNumber);
            string source = map.Text(row.Cells, photoKey);
            if (source.Length == 0)
            {
                continue;
            }

            // the card already exists - a photo error is a warning, not an error of the whole row
            try
            {
                PhotoDownload download = context.Downloads is { } downloads
                    ? await downloads.TakeAsync(source)
                    : new PhotoDownload(null, "photo was not downloaded");
                PhotoSaveResult saved = await _photos.SaveAsync(gid.GidNumber, download, new PhotoTargets(row.Flag(photoKey, PhotoFlags.B2B), row.Flag(photoKey, PhotoFlags.Api)), _xl.OperatorIdent, cancellationToken);
                if (saved.Status == PhotoSaveStatus.Failed)
                {
                    outcome.Warning($"Photo {photoNumber}: {saved.Error}");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                outcome.Warning($"Photo {photoNumber}: {ex.Message}");
            }
        }

        return outcome;
    }

    private static async Task RunStepAsync(RowOutcome outcome, string step, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            outcome.Warning($"{step}: {ex.Message}");
        }
    }

    private static ProductFieldUpdate BuildFieldUpdate(ProductCardRow row, ColumnMap map) => new()
    {
        Name1 = NullIfEmpty(map.Text(row.Cells, F.Name1)),
        Weight = ValueParser.TryParseDecimal(map.Text(row.Cells, F.Weight), out decimal weight) ? weight : null,
        Pcn = NullIfEmpty(map.Code(row.Cells, F.Pcn)),
        CountryOfOrigin = NullIfEmpty(map.Code(row.Cells, F.CountryOfOrigin).ToUpperInvariant()),
        Certificate = NullIfEmpty(map.Text(row.Cells, F.Certificate)),
        VolumeLiters = ValueParser.TryParseDecimal(map.Text(row.Cells, F.Volume), out decimal volume) ? volume : null,
        VolumeUnit = NullIfEmpty(map.Text(row.Cells, F.VolumeUnit)),

        // always set - choosing a group in XL may change them
        EShop = row.EShop,
        InPriceList = row.InPriceList,
    };

    private List<NameTranslation> BuildTranslations(ProductCardRow row, ColumnMap map)
    {
        var result = new List<NameTranslation>();
        foreach (TranslationLanguage language in F.Languages)
        {
            string text = map.Text(row.Cells, language.FieldKey);
            if (text.Length > 0 && _resolvedLanguages.TryGetValue(language.Code, out XlLanguage? xlLanguage))
            {
                int codePage = XlTextEncoding.CodePageForCulture(xlLanguage.Culture);
                result.Add(new NameTranslation(xlLanguage.Id, XlTextEncoding.EncodeForDatabase(text, codePage)));
            }
        }

        return result;
    }

    private static IEnumerable<string> PhotoSources(ProductCardRow row, ColumnMap map)
    {
        for (int i = 1; i <= F.MaxPhotos; i++)
        {
            string url = map.Text(row.Cells, F.PhotoKey(i));
            if (url.Length > 0)
            {
                yield return url;
            }
        }
    }

    private static void CheckDecimal(ColumnMap map, ProductCardRow row, string key, string name, RowOutcome outcome, decimal min, decimal max)
    {
        string text = map.Text(row.Cells, key);
        if (text.Length == 0)
        {
            return;
        }

        if (!ValueParser.TryParseDecimal(text, out decimal value))
        {
            outcome.Error($"{name}: '{text}' is not a number");
        }
        else if (value < min || value > max)
        {
            outcome.Error($"{name}: value {text} is out of range");
        }
    }

    private static bool TryParseFlag(string text, out int value)
    {
        value = 0;
        if (ValueParser.TryParseInt(text, out int number) && number is 0 or 1)
        {
            value = number;
            return true;
        }

        if (ValueParser.TryParseBool(text, out bool flag))
        {
            value = flag ? 1 : 0;
            return true;
        }

        return false;
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    public sealed class Context
    {
        public Context(Dictionary<string, int> existingCodes, Dictionary<string, List<string>> supplierCodeUsage, HashSet<int> duplicateRows)
        {
            ExistingCodes = existingCodes;
            SupplierCodeUsage = supplierCodeUsage;
            DuplicateRows = duplicateRows;
        }

        public Dictionary<string, int> ExistingCodes { get; }

        public Dictionary<string, List<string>> SupplierCodeUsage { get; }

        public HashSet<int> DuplicateRows { get; }

        public PhotoPrefetcher? Downloads { get; set; }
    }
}
