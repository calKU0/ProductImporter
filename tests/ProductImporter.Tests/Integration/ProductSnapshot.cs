using Dapper;
using Microsoft.Data.SqlClient;

namespace ProductImporter.Tests.Integration;

/// <summary>
/// Captures the state of a test product (card fields, descriptions, name translations, photos)
/// and restores it after the test - tests write to the database but do not leave it dirty.
/// </summary>
public sealed class ProductSnapshot : IAsyncDisposable
{
    private readonly TestDatabase _db;
    private dynamic? _fields;
    private dynamic? _descriptions;
    private List<(int Jezyk, string Tekst)> _translations = [];
    private HashSet<int> _photoIds = [];

    private ProductSnapshot(TestDatabase db, int gid, string code)
    {
        _db = db;
        Gid = gid;
        Code = code;
    }

    public int Gid { get; }

    public string Code { get; }

    /// <summary>Newest product in the test database.</summary>
    public static async Task<ProductSnapshot> TakeAsync(TestDatabase db)
    {
        (int gid, string code) = await TestProductAsync(db);
        var snapshot = new ProductSnapshot(db, gid, code);
        await snapshot.CaptureAsync();
        return snapshot;
    }

    public static async Task<(int Gid, string Code)> TestProductAsync(TestDatabase db)
    {
        await using SqlConnection connection = await db.OpenAsync();
        return await connection.QuerySingleAsync<(int, string)>(
            "select top 1 Twr_GIDNumer, rtrim(Twr_Kod) from CDN.TwrKarty where Twr_GIDTyp = 16 and Twr_Typ = 1 order by Twr_GIDNumer desc");
    }

    public async Task<int> PhotoCountAsync() =>
        await _db.ScalarAsync<int>("select count(*) from CDN.DaneObiekty where DAO_ObiTyp = 16 and DAO_ObiNumer = @gid", new { gid = Gid });

    public async ValueTask DisposeAsync()
    {
        await using SqlConnection connection = await _db.OpenAsync();
        await connection.ExecuteAsync(
            """
            update CDN.TwrKarty set Twr_Nazwa1 = @Twr_Nazwa1, Twr_Waga = @Twr_Waga, Twr_WagaBrutto = @Twr_WagaBrutto, Twr_WJm = @Twr_WJm,
                Twr_WJmBrutto = @Twr_WJmBrutto, Twr_PCN = @Twr_PCN, Twr_KrajPoch = @Twr_KrajPoch, Twr_ESklep = @Twr_ESklep,
                Twr_WCenniku = @Twr_WCenniku, Twr_Certyfikat = @Twr_Certyfikat, Twr_ObjetoscL = @Twr_ObjetoscL, Twr_WymJm = @Twr_WymJm
            where Twr_GIDNumer = @Twr_GIDNumer
            """,
            (object)_fields!);

        if (_descriptions is null)
        {
            await connection.ExecuteAsync("delete from CDN.TwrAplikacjeOpisy where TPO_ObiTyp = 16 and TPO_ObiNumer = @gid and TPO_JezykId = 0", new { gid = Gid });
        }
        else
        {
            await connection.ExecuteAsync(
                "update CDN.TwrAplikacjeOpisy set TPO_OpisKrotki = @TPO_OpisKrotki, TPO_MetaOpis = @TPO_MetaOpis, TPO_SlowaKluczowe = @TPO_SlowaKluczowe, TPO_CzasModyfikacji = @TPO_CzasModyfikacji where TPO_ObiTyp = 16 and TPO_ObiNumer = @TPO_ObiNumer and TPO_JezykId = 0",
                (object)_descriptions);
        }

        await connection.ExecuteAsync("delete from CDN.Tlumaczenia where TLM_Typ = 16 and TLM_Numer = @gid and TLM_Pole = 2", new { gid = Gid });
        foreach ((int jezyk, string tekst) in _translations)
        {
            await connection.ExecuteAsync(
                "insert into CDN.Tlumaczenia (TLM_Typ, TLM_Numer, TLM_Lp, TLM_Pole, TLM_Jezyk, TLM_Tekst) values (16, @gid, 0, 2, @jezyk, @tekst)",
                new { gid = Gid, jezyk, tekst = new DbString { Value = tekst, IsAnsi = true, Length = 2048 } });
        }

        var newPhotos = (await connection.QueryAsync<int>("select DAO_DABId from CDN.DaneObiekty where DAO_ObiTyp = 16 and DAO_ObiNumer = @gid", new { gid = Gid }))
            .Where(id => !_photoIds.Contains(id))
            .ToList();
        await DeletePhotosAsync(connection, newPhotos);
    }

    public static async Task DeletePhotosAsync(SqlConnection connection, IReadOnlyCollection<int> dabIds)
    {
        if (dabIds.Count == 0)
        {
            return;
        }

        await connection.ExecuteAsync("delete from CDN.DaneObiekty where DAO_DABId in @ids", new { ids = dabIds });
        await connection.ExecuteAsync("delete from CDN.DaneBinarne where DAB_ID in @ids", new { ids = dabIds });
    }

    private async Task CaptureAsync()
    {
        await using SqlConnection connection = await _db.OpenAsync();
        _fields = await connection.QuerySingleAsync(
            """
            select Twr_GIDNumer, Twr_Nazwa1, Twr_Waga, Twr_WagaBrutto, Twr_WJm, Twr_WJmBrutto, Twr_PCN, Twr_KrajPoch, Twr_ESklep,
                   Twr_WCenniku, Twr_Certyfikat, Twr_ObjetoscL, Twr_WymJm
            from CDN.TwrKarty where Twr_GIDNumer = @gid
            """,
            new { gid = Gid });
        _descriptions = await connection.QuerySingleOrDefaultAsync(
            "select TPO_ObiNumer, TPO_OpisKrotki, TPO_MetaOpis, TPO_SlowaKluczowe, TPO_CzasModyfikacji from CDN.TwrAplikacjeOpisy where TPO_ObiTyp = 16 and TPO_ObiNumer = @gid and TPO_JezykId = 0",
            new { gid = Gid });
        _translations = (await connection.QueryAsync<(int, string)>(
            "select TLM_Jezyk, TLM_Tekst from CDN.Tlumaczenia where TLM_Typ = 16 and TLM_Numer = @gid and TLM_Pole = 2",
            new { gid = Gid })).ToList();
        _photoIds = (await connection.QueryAsync<int>("select DAO_DABId from CDN.DaneObiekty where DAO_ObiTyp = 16 and DAO_ObiNumer = @gid", new { gid = Gid })).ToHashSet();
    }
}
