using Dapper;
using Microsoft.Data.SqlClient;

namespace ProductImporter.Core.Data;

public sealed class ContractorRepository
{
    private readonly IDbConnectionFactory _db;

    public ContractorRepository(IDbConnectionFactory db)
    {
        DapperSetup.EnsureInitialized();
        _db = db;
    }

    /// <summary>Name (Knt_Nazwa1) -> contractor GIDNumers. A list, because the name is not unique.</summary>
    public async Task<Dictionary<string, List<int>>> GetIdsByNameAsync(IEnumerable<string> names, CancellationToken ct = default)
    {
        var result = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        List<string> distinct = Batching.DistinctNonEmpty(names);
        if (distinct.Count == 0)
        {
            return result;
        }

        await using SqlConnection connection = await _db.OpenAsync(ct);
        foreach (string[] chunk in Batching.Chunks(distinct))
        {
            var rows = await connection.QueryAsync<(string Name, int Gid)>(new CommandDefinition(
                "select Knt_Nazwa1, Knt_GIDNumer from CDN.KntKarty with (nolock) where Knt_Nazwa1 in @names",
                new { names = chunk },
                cancellationToken: ct));
            foreach ((string name, int gid) in rows)
            {
                string key = name.TrimEnd();
                if (!result.TryGetValue(key, out List<int>? list))
                {
                    result[key] = list = [];
                }

                list.Add(gid);
            }
        }

        return result;
    }

    public async Task<string?> GetDisplayNameAsync(int contractorGid, CancellationToken ct = default)
    {
        await using SqlConnection connection = await _db.OpenAsync(ct);
        return await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            "select rtrim(Knt_Akronim) + ' - ' + rtrim(Knt_Nazwa1) from CDN.KntKarty where Knt_GIDNumer = @gid",
            new { gid = contractorGid },
            cancellationToken: ct));
    }
}
