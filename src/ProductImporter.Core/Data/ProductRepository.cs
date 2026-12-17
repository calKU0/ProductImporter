using Dapper;
using ProductImporter.Core.Configuration;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace ProductImporter.Core.Data;

/// <summary>Product card fields updated after the card is created through the API (null = unchanged).</summary>
public sealed record ProductFieldUpdate
{
    public string? Name1 { get; init; }

    /// <summary>Net weight = gross weight, unit Kg.</summary>
    public decimal? Weight { get; init; }

    public string? Pcn { get; init; }

    public string? CountryOfOrigin { get; init; }

    public bool? EShop { get; init; }

    public bool? InPriceList { get; init; }

    public string? Certificate { get; init; }

    public decimal? VolumeLiters { get; init; }

    public string? VolumeUnit { get; init; }
}

/// <summary>Product descriptions for applications (CDN.TwrAplikacjeOpisy). Null = unchanged.</summary>
public sealed record ProductDescriptions(string? OpisKrotki, string? MetaOpis, string? SlowaKluczowe)
{
    public bool IsEmpty => OpisKrotki is null && MetaOpis is null && SlowaKluczowe is null;
}

/// <summary>Product name translation. The text must already be encoded (<see cref="Text.XlTextEncoding"/>).</summary>
public sealed record NameTranslation(int LanguageId, string EncodedText);

public sealed class ProductRepository
{
    public const int ProductGidTyp = 16;
    private const int TranslationFieldName = 2; // TLM_Pole = 2 -> product name

    private readonly IDbConnectionFactory _db;
    private readonly ProductImporterOptions _options;

    public ProductRepository(IDbConnectionFactory db, IOptions<ProductImporterOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        DapperSetup.EnsureInitialized();
        _db = db;
        _options = options.Value;
    }

    /// <summary>Product code -> GIDNumer (for existing products).</summary>
    public async Task<Dictionary<string, int>> GetIdsByCodeAsync(IEnumerable<string> codes, CancellationToken ct = default)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        List<string> distinct = Batching.DistinctNonEmpty(codes);
        if (distinct.Count == 0)
        {
            return result;
        }

        await using SqlConnection connection = await _db.OpenAsync(ct);
        foreach (string[] chunk in Batching.Chunks(distinct))
        {
            var rows = await connection.QueryAsync<(string Kod, int Gid)>(new CommandDefinition(
                "select Twr_Kod, Twr_GIDNumer from CDN.TwrKarty with (nolock) where Twr_GIDTyp = 16 and Twr_Kod in @codes",
                new { codes = chunk },
                cancellationToken: ct));
            foreach ((string kod, int gid) in rows)
            {
                result[kod.TrimEnd()] = gid;
            }
        }

        return result;
    }

    /// <summary>
    /// Supplier code (CDN.TwrKody) -> products with a class 8 supplier. A list, because the same code can appear on several products.
    /// </summary>
    public async Task<Dictionary<string, List<int>>> GetIdsBySupplierCodeAsync(IEnumerable<string> supplierCodes, CancellationToken ct = default)
    {
        var result = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        List<string> distinct = Batching.DistinctNonEmpty(supplierCodes);
        if (distinct.Count == 0)
        {
            return result;
        }

        const string sql = """
            select distinct k.TwK_Kod, k.TwK_TwrNumer
            from CDN.TwrKody k with (nolock)
            where k.TwK_Kod in @codes
              and exists (select 1 from CDN.TwrDost d with (nolock) where d.TWD_TwrNumer = k.TwK_TwrNumer and d.TWD_KlasaKnt = 8)
            """;

        await using SqlConnection connection = await _db.OpenAsync(ct);
        foreach (string[] chunk in Batching.Chunks(distinct))
        {
            var rows = await connection.QueryAsync<(string Kod, int Gid)>(new CommandDefinition(sql, new { codes = chunk }, cancellationToken: ct));
            foreach ((string kod, int gid) in rows)
            {
                string key = kod.TrimEnd();
                if (!result.TryGetValue(key, out List<int>? list))
                {
                    result[key] = list = [];
                }

                list.Add(gid);
            }
        }

        return result;
    }

    /// <summary>Supplier code -> codes of the products it already appears on.</summary>
    public async Task<Dictionary<string, List<string>>> GetProductsUsingSupplierCodesAsync(IEnumerable<string> supplierCodes, CancellationToken ct = default)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        List<string> distinct = Batching.DistinctNonEmpty(supplierCodes);
        if (distinct.Count == 0)
        {
            return result;
        }

        await using SqlConnection connection = await _db.OpenAsync(ct);
        foreach (string[] chunk in Batching.Chunks(distinct))
        {
            var rows = await connection.QueryAsync<(string KodDostawcy, string KodTowaru)>(new CommandDefinition(
                "select k.TwK_Kod, t.Twr_Kod from CDN.TwrKody k with (nolock) join CDN.TwrKarty t with (nolock) on t.Twr_GIDNumer = k.TwK_TwrNumer where k.TwK_Kod in @codes",
                new { codes = chunk },
                cancellationToken: ct));
            foreach ((string kodDostawcy, string kodTowaru) in rows)
            {
                string key = kodDostawcy.TrimEnd();
                if (!result.TryGetValue(key, out List<string>? list))
                {
                    result[key] = list = [];
                }

                list.Add(kodTowaru.TrimEnd());
            }
        }

        return result;
    }

    /// <summary>Full product group path in the format expected by XLTowarInfo.TwrGrupa.</summary>
    public async Task<string?> GetGroupPathAsync(int groupGid, CancellationToken ct = default)
    {
        await using SqlConnection connection = await _db.OpenAsync(ct);
        return await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            @"select REPLACE(CDN.TwrGrupaPelnaNazwa(TwG_GIDNumer), '/', '\|') from CDN.TwrGrupy where TwG_GIDTyp = -16 and TwG_GIDFirma = @firma and TwG_GIDNumer = @gid",
            new { firma = _options.CompanyGid, gid = groupGid },
            cancellationToken: ct));
    }

    /// <summary>Updates the card fields in a single query (triggers on CDN.TwrKarty fire once, not once per field).</summary>
    public async Task UpdateFieldsAsync(int productGid, ProductFieldUpdate update, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        var sets = new List<string>();
        var parameters = new DynamicParameters();
        parameters.Add("gid", productGid);

        void Set(string column, string parameter, object? value)
        {
            if (value is null)
            {
                return;
            }

            sets.Add($"{column} = @{parameter}");
            parameters.Add(parameter, value);
        }

        Set("Twr_Nazwa1", "nazwa1", update.Name1);
        if (update.Weight is decimal weight)
        {
            Set("Twr_Waga", "waga", weight);
            Set("Twr_WagaBrutto", "wagaBrutto", weight);
            Set("Twr_WJm", "wjm", "Kg");
            Set("Twr_WJmBrutto", "wjmBrutto", "Kg");
        }

        Set("Twr_PCN", "pcn", update.Pcn);
        Set("Twr_KrajPoch", "kraj", update.CountryOfOrigin);
        Set("Twr_ESklep", "esklep", update.EShop is bool e ? (byte)(e ? 1 : 0) : null);
        Set("Twr_WCenniku", "wcenniku", update.InPriceList is bool w ? (byte)(w ? 1 : 0) : null);
        Set("Twr_Certyfikat", "certyfikat", update.Certificate);
        if (update.VolumeLiters is decimal volume)
        {
            Set("Twr_ObjetoscL", "objetosc", volume);
            Set("Twr_WymJm", "wymjm", update.VolumeUnit);
        }

        if (sets.Count == 0)
        {
            return;
        }

        // column names come only from the constants above - no SQL injection risk
        string sql = $"update CDN.TwrKarty set {string.Join(", ", sets)} where Twr_GIDTyp = 16 and Twr_GIDNumer = @gid";
        await using SqlConnection connection = await _db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(sql, parameters, cancellationToken: ct));
    }

    public async Task UpsertDescriptionsAsync(int productGid, ProductDescriptions descriptions, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(descriptions);
        if (descriptions.IsEmpty)
        {
            return;
        }

        string sql = $"""
            if exists (select 1 from CDN.TwrAplikacjeOpisy where TPO_ObiTyp = @typ and TPO_ObiNumer = @gid and TPO_JezykId = 0)
                update CDN.TwrAplikacjeOpisy
                set TPO_OpisKrotki = isnull(@krotki, TPO_OpisKrotki),
                    TPO_MetaOpis = isnull(@meta, TPO_MetaOpis),
                    TPO_SlowaKluczowe = isnull(@slowa, TPO_SlowaKluczowe),
                    TPO_CzasModyfikacji = {Batching.XlNowSql}
                where TPO_ObiTyp = @typ and TPO_ObiNumer = @gid and TPO_JezykId = 0
            else
                insert into CDN.TwrAplikacjeOpisy
                    (TPO_ObiNumer, TPO_ObiTyp, TPO_JezykId, TPO_TytulStrony, TPO_SlowaKluczowe, TPO_OpisKrotki, TPO_MetaOpis,
                     TPO_Url, TPO_SlowaKluczoweW, TPO_CzasModyfikacji, TPO_Nazwa, TPO_Opis)
                values
                    (@gid, @typ, 0, '', isnull(@slowa, ''), isnull(@krotki, ''), isnull(@meta, ''),
                     '', '', {Batching.XlNowSql}, '', '')
            """;

        await using SqlConnection connection = await _db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new { gid = productGid, typ = ProductGidTyp, krotki = descriptions.OpisKrotki, meta = descriptions.MetaOpis, slowa = descriptions.SlowaKluczowe },
            cancellationToken: ct));
    }

    /// <summary>Saves product name translations (CDN.Tlumaczenia, TLM_Pole = 2) - insert or update.</summary>
    public async Task UpsertNameTranslationsAsync(int productGid, IReadOnlyCollection<NameTranslation> translations, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(translations);
        if (translations.Count == 0)
        {
            return;
        }

        const string sql = """
            update CDN.Tlumaczenia set TLM_Tekst = @tekst
            where TLM_Typ = @typ and TLM_Numer = @gid and TLM_Lp = 0 and TLM_Pole = @pole and TLM_Jezyk = @jezyk;
            if @@ROWCOUNT = 0
                insert into CDN.Tlumaczenia (TLM_Typ, TLM_Numer, TLM_Lp, TLM_Pole, TLM_Jezyk, TLM_Tekst)
                values (@typ, @gid, 0, @pole, @jezyk, @tekst);
            """;

        await using SqlConnection connection = await _db.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(ct);
        var parameters = translations.Select(t => new { typ = ProductGidTyp, gid = productGid, pole = TranslationFieldName, jezyk = t.LanguageId, tekst = t.EncodedText });
        await connection.ExecuteAsync(new CommandDefinition(sql, parameters, transaction, cancellationToken: ct));
        await transaction.CommitAsync(ct);
    }

    /// <summary>Fills in GTU and MPP on the supplier's products based on CN codes.</summary>
    public async Task<int> UpdateGtuMppAsync(int supplierGid, CancellationToken ct = default)
    {
        const string sql = """
            update t set Twr_GrupaJpk = isnull(g.gtu, '')
            from CDN.TwrKarty t
            join CDN.TwrDost d on t.Twr_GIDNumer = d.TWD_TwrNumer
            join dbo.KODY_GTU_CN g on (LEFT(t.Twr_PCN, 8) like g.[CN2020-PKWIU2015] + '%' or (t.Twr_Sww != '' and t.Twr_Sww like g.[CN2020-PKWIU2015] + '%'))
            where d.TWD_KntNumer = @knt and isnull(g.gtu, '') != '' and isnull(g.ex, '') = '';

            declare @gtu int = @@ROWCOUNT;

            update t set Twr_MPP = 1
            from CDN.TwrKarty t
            join CDN.TwrDost d on t.Twr_GIDNumer = d.TWD_TwrNumer
            join dbo.KODY_CN_MPP m on (LEFT(t.Twr_PCN, 8) like m.[CN2020] + '%' or (t.Twr_Sww != '' and t.Twr_Sww like m.[CN2020] + '%'))
            where d.TWD_KntNumer = @knt and m.[EX] = 0;

            select @gtu + @@ROWCOUNT;
            """;

        await using SqlConnection connection = await _db.OpenAsync(ct);
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(sql, new { knt = supplierGid }, commandTimeout: 300, cancellationToken: ct));
    }
}
