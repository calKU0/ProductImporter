namespace ProductImporter.Core.Import.Products;

/// <summary>Product name translation language available in the product card import.</summary>
/// <param name="Code">ISO 639-1 code (en, de, da...).</param>
/// <param name="Label">English language name.</param>
/// <param name="PreferredCultures">Cultures in the ERP "Languages" dictionary (SLW_WartoscS1), in order of preference.</param>
/// <param name="LegacyNames">Names used by the previous program version / alternative column headers.</param>
public sealed record TranslationLanguage(string Code, string Label, IReadOnlyList<string> PreferredCultures, IReadOnlyList<string> LegacyNames)
{
    public string FieldKey => ProductCardFields.TranslationPrefix + Code;
}

/// <summary>Field keys of the product card import.</summary>
/// <remarks>
/// Keys are stored in mapping templates. Keys from earlier versions are kept as aliases,
/// so old templates and spreadsheets with the original (Polish) headers still map automatically.
/// </remarks>
public static class ProductCardFields
{
    public const string Code = "code";
    public const string Name = "name";
    public const string Name1 = "name1";
    public const string Description = "description";
    public const string Symbol = "symbol";
    public const string Ean = "ean";
    public const string Pcn = "pcn";
    public const string CountryOfOrigin = "country_of_origin";
    public const string Weight = "weight";
    public const string Volume = "volume";
    public const string VolumeUnit = "volume_unit";
    public const string Certificate = "certificate";
    public const string ShortDescription = "short_description";
    public const string MetaDescription = "meta_description";
    public const string TechnicalParameters = "technical_parameters";
    public const string SupplierCode = "supplier_code";
    public const string SupplierExtraCode = "supplier_extra_code";
    public const string SupplierPrice = "supplier_price";
    public const string SupplierCurrency = "supplier_currency";
    public const string SupplierNotes = "supplier_notes";
    public const string SupplierLeadTime = "supplier_lead_time";
    public const string SupplierPreferred = "supplier_preferred";
    public const string SupplierEoq = "supplier_eoq";
    public const string SupplierOrderMultiple = "supplier_order_multiple";
    public const string PriceRetail = "price_retail";
    public const string PriceWholesale1 = "price_wholesale1";
    public const string PriceWholesale2 = "price_wholesale2";
    public const string PriceWholesale3 = "price_wholesale3";
    public const string PriceMinimum = "price_minimum";
    public const string PriceSpecial = "price_special";
    public const string TranslationPrefix = "translation_";
    public const string PhotoPrefix = "photo_";
    public const int MaxPhotos = 3;

    /// <summary>Supplier fields - require a supplier (contractor) to be selected.</summary>
    public static readonly IReadOnlyList<string> SupplierFields =
    [
        SupplierCode, SupplierExtraCode, SupplierPrice, SupplierCurrency, SupplierNotes,
        SupplierLeadTime, SupplierPreferred, SupplierEoq, SupplierOrderMultiple,
    ];

    /// <summary>Prices: field key -> (price number in the ERP, display name, legacy key/header).</summary>
    public static readonly IReadOnlyDictionary<string, (int Number, string Name, string LegacyKey)> Prices = new Dictionary<string, (int, string, string)>
    {
        [PriceRetail] = (4, "Retail", "cena_detal"),
        [PriceWholesale1] = (3, "Wholesale 1", "cena_hurt1"),
        [PriceWholesale2] = (6, "Wholesale 2", "cena_hurt2"),
        [PriceWholesale3] = (7, "Wholesale 3", "cena_hurt3"),
        [PriceMinimum] = (5, "Minimum", "cena_min"),
        [PriceSpecial] = (8, "Special", "cena_specjalna"),
    };

    public static readonly IReadOnlyList<TranslationLanguage> Languages =
    [
        new("en", "English", ["en-GB", "en"], ["Nazwa Angielski", "Angielski", "nazwa_en", "Name English"]),
        new("de", "German", ["de-DE", "de"], ["Nazwa Niemiecki", "Niemiecki", "nazwa_de", "Name German"]),
        new("da", "Danish", ["da-DK", "da"], ["Nazwa Duński", "Duński", "nazwa_dk", "tlumaczenie_dk", "dk", "Name Danish"]),
        new("es", "Spanish", ["es-ES", "es"], ["Nazwa Hiszpański", "Hiszpański", "nazwa_es", "Name Spanish"]),
        new("fr", "French", ["fr-FR", "fr"], ["Nazwa Francuski", "Francuski", "nazwa_fr", "Name French"]),
        new("nl", "Dutch", ["nl-NL", "nl-BE", "nl"], ["Nazwa Holenderski", "Holenderski", "Niderlandzki", "nazwa_nl", "Name Dutch"]),
        new("pt", "Portuguese", ["pt-PT", "pt-BR", "pt"], ["Nazwa Portugalski", "Portugalski", "nazwa_pt", "Name Portuguese"]),
        new("ro", "Romanian", ["ro-RO", "ro"], ["Nazwa Rumuński", "Rumuński", "nazwa_ro", "Name Romanian"]),
        new("ru", "Russian", ["ru-RU", "ru"], ["Nazwa Rosyjski", "Rosyjski", "nazwa_ru", "Name Russian"]),
        new("uk", "Ukrainian", ["uk-UA", "uk"], ["Nazwa Ukraiński", "Ukraiński", "nazwa_ua", "nazwa_uk", "Name Ukrainian"]),
        new("bg", "Bulgarian", ["bg-BG", "bg"], ["Nazwa Bułgarski", "Bułgarski", "nazwa_bg", "Name Bulgarian"]),
    ];

    public static string PhotoKey(int number) => PhotoPrefix + number;

    public static IReadOnlyList<ImportField> Build()
    {
        var fields = new List<ImportField>
        {
            new(Code, "Code", IsRequired: true, Aliases: ["kod", "Kod towaru", "Product code", "Twr_Kod"]),
            new(Name, "Name", IsRequired: true, Aliases: ["nazwa", "Nazwa towaru", "Product name", "Twr_Nazwa"]),
            new(Name1, "Name1", Aliases: ["nazwa1"]),
            new(Description, "Description", Aliases: ["opis"]),
            new(Symbol, "Symbol"),
            new(Ean, "EAN"),
            new(Pcn, "PCN", Aliases: ["CN", "Kod CN", "CN code"]),
            new(CountryOfOrigin, "Country of origin", Aliases: ["kraj_pochodzenia", "Kraj pochodzenia"]),
            new(Weight, "Weight", Aliases: ["waga"]),
            new(Volume, "Volume", Aliases: ["objetosc", "Objętość"]),
            new(VolumeUnit, "Volume unit", Aliases: ["objetosc_jm", "Objętość jednostka"]),
            new(Certificate, "Certificate", Aliases: ["certyfikat"]),
            new(ShortDescription, "Short description", Aliases: ["opis_krotki", "Opis krótki", "TPO_OpisKrotki"]),
            new(MetaDescription, "Meta description", Aliases: ["meta_opis", "Meta opis"]),
            new(TechnicalParameters, "Technical parameters", Aliases: ["parametry_techniczne", "Parametry techniczne"]),
            new(SupplierCode, "Supplier product code", Aliases: ["dostawca_kod", "Dostawca kod towaru", "Kod dostawcy"]),
            new(SupplierExtraCode, "Supplier additional code", Aliases: ["dostawca_kod_dodatkowy", "Dostawca dodatkowy kod"]),
            new(SupplierPrice, "Supplier price", Aliases: ["dostawca_cena", "Dostawca cena towaru"]),
            new(SupplierCurrency, "Supplier currency", Aliases: ["dostawca_waluta", "Dostawca waluta"]),
            new(SupplierNotes, "Supplier notes", Aliases: ["dostawca_notatki", "Dostawca notatki"]),
            new(SupplierLeadTime, "Supplier lead time (days)", Aliases: ["dostawca_czas_dostawy", "Dostawca czas dostawy"]),
            new(SupplierPreferred, "Preferred supplier", Aliases: ["dostawca_proponowany", "Dostawca proponowany"]),
            new(SupplierEoq, "Supplier EOQ", Aliases: ["dostawca_eoq", "Dostawca EOQ"]),
            new(SupplierOrderMultiple, "Supplier order multiple", Aliases: ["dostawca_ilosc_zam_wiel", "Dostawca ilość zam wiel", "Ilość Zam Wiel"]),
        };

        fields.AddRange(Prices.Select(p => new ImportField(p.Key, $"Price: {p.Value.Name}", Aliases: [p.Value.LegacyKey])));
        fields.AddRange(Languages.Select(l => new ImportField(
            l.FieldKey,
            $"Name translation {l.Code.ToUpperInvariant()} ({l.Label})",
            Aliases: [.. l.LegacyNames, "tlumaczenie " + l.Code, "translation " + l.Code, "nazwa " + l.Code, "name " + l.Code])));
        for (int i = 1; i <= MaxPhotos; i++)
        {
            // the next photo becomes available only after the previous one is mapped
            fields.Add(new ImportField(
                PhotoKey(i),
                $"Photo {i} (URL)",
                RequiresKey: i > 1 ? PhotoKey(i - 1) : null,
                Aliases: [$"zdjecie_{i}", $"zdjęcie {i}", $"photo {i}", $"image {i}", $"foto {i}", $"url {i}"],
                Flags: PhotoFlags.All));
        }

        return fields;
    }
}
