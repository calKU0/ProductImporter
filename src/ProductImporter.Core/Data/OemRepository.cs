using Dapper;
using Microsoft.Data.SqlClient;

namespace ProductImporter.Core.Data;

/// <summary>Link between an OEM code and a product (dbo.TwrKodyOem).</summary>
public sealed record OemLink(int ProductGid, int? ProducerGid, string Oem);

public sealed class OemRepository
{
    private readonly IDbConnectionFactory _db;

    public OemRepository(IDbConnectionFactory db)
    {
        DapperSetup.EnsureInitialized();
        _db = db;
    }

    /// <summary>All existing links for the given OEM codes.</summary>
    public async Task<IReadOnlyList<OemLink>> GetByOemCodesAsync(IEnumerable<string> oemCodes, CancellationToken ct = default)
    {
        var result = new List<OemLink>();
        List<string> codes = Batching.DistinctNonEmpty(oemCodes);
        if (codes.Count == 0)
        {
            return result;
        }

        await using SqlConnection connection = await _db.OpenAsync(ct);
        foreach (string[] chunk in Batching.Chunks(codes))
        {
            var rows = await connection.QueryAsync<(int TwrNumer, int? KntNumer, string Oem)>(new CommandDefinition(
                "select TKO_TwrNumer, TKO_KntNumer, TKO_Oem from dbo.TwrKodyOem with (nolock) where TKO_Oem in @codes",
                new { codes = chunk },
                cancellationToken: ct));
            result.AddRange(rows.Select(r => new OemLink(r.TwrNumer, r.KntNumer, r.Oem.TrimEnd())));
        }

        return result;
    }

    public async Task InsertAsync(OemLink link, bool showInB2B, bool searchInB2B, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(link);
        await using SqlConnection connection = await _db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            insert into dbo.TwrKodyOem (TKO_TwrNumer, TKO_KntNumer, TKO_Oem, TKO_SzukajB2B, TKO_PokazB2B, TKO_IloscWyszukiwan)
            values (@twr, @knt, @oem, @szukaj, @pokaz, 0)
            """,
            new { twr = link.ProductGid, knt = link.ProducerGid, oem = link.Oem, szukaj = (byte)(searchInB2B ? 1 : 0), pokaz = (byte)(showInB2B ? 1 : 0) },
            cancellationToken: ct));
    }
}
