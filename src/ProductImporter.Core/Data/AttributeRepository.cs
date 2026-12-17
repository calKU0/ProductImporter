using Dapper;
using Microsoft.Data.SqlClient;

namespace ProductImporter.Core.Data;

public enum AttributeKind
{
    Other = 0,
    Text = 1,
    Number = 2,

    /// <summary>YES/NO flag (AtK_Typ = 1).</summary>
    Flag = 3,
}

/// <summary>Attribute class (CDN.AtrybutyKlasy).</summary>
public sealed class AttributeClass
{
    public required int Id { get; init; }

    public required string Name { get; init; }

    public required AttributeKind Kind { get; init; }

    /// <summary>The value must come from the CDN.AtrybutyWartosci list.</summary>
    public required bool FromList { get; init; }

    /// <summary>XL format, e.g. "@n7.2", "@s100".</summary>
    public string Format { get; init; } = string.Empty;

    public HashSet<string> AllowedValues { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class AttributeRepository
{
    private readonly IDbConnectionFactory _db;

    public AttributeRepository(IDbConnectionFactory db)
    {
        DapperSetup.EnsureInitialized();
        _db = db;
    }

    /// <summary>
    /// Names of attributes assigned to products, in the format "Set\Class" (or the class alone),
    /// in the same order as in the previous version of the program.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetProductAttributeNamesAsync(CancellationToken ct = default)
    {
        // AtO_AtKId > 0 - class assigned directly to the product; AtO_AtKId < 0 - attribute set (AKp_Id = -AtO_AtKId)
        const string sql = """
            SELECT NazwaAtrybutu FROM (
                SELECT case when isnull(AKp_Nazwa, '') = '' then AtK_Nazwa else AKp_Nazwa + '\' + AtK_Nazwa end as NazwaAtrybutu,
                       case when AKp_Id = 9 then 999999998 when AKp_Id = 21 then 959935129 when AKp_Id = 37 then 960292552 else isnull(AKp_CzasModyfikacji, 999999999) end as Sortowanie
                from CDN.AtrybutyKlasy
                join CDN.AtrybutyObiekty on AtK_ID = AtO_AtKId and AtO_AtKID > 0 and AtO_GidTyp = 16
                left join CDN.AtrKompletyLinki on AtK_ID = AKl_AtKId
                left join CDN.AtrybutyKomplety on AKp_Id = AKl_AKpID
                UNION
                SELECT AKp_Nazwa + '\' + AtK_Nazwa,
                       case when AKp_Id = 9 then 999999998 when AKp_Id = 21 then 959935129 when AKp_Id = 37 then 960292552 else isnull(AKp_CzasModyfikacji, 999999999) end
                from CDN.AtrybutyObiekty
                join CDN.AtrybutyKomplety on AKp_Id = -AtO_AtKId
                join CDN.AtrKompletyLinki on AKl_AKpID = AKp_Id
                join CDN.AtrybutyKlasy on AtK_ID = AKl_AtKId
                where AtO_AtKId < 0 and AtO_GidTyp = 16
            ) x
            order by Sortowanie, NazwaAtrybutu
            """;

        await using SqlConnection connection = await _db.OpenAsync(ct);
        var names = await connection.QueryAsync<string>(new CommandDefinition(sql, cancellationToken: ct));
        return names.Select(n => n.TrimEnd()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Class definitions (with the allowed list values) by class name.</summary>
    public async Task<Dictionary<string, AttributeClass>> GetClassesAsync(IEnumerable<string> classNames, CancellationToken ct = default)
    {
        var result = new Dictionary<string, AttributeClass>(StringComparer.OrdinalIgnoreCase);
        List<string> names = Batching.DistinctNonEmpty(classNames);
        if (names.Count == 0)
        {
            return result;
        }

        const string sql = """
            select AtK_ID as Id, rtrim(AtK_Nazwa) as Name, rtrim(isnull(AtK_Format, '')) as Format,
                   case when AtK_Typ = 1 then 3 when AtK_Format like '@s%' then 1 when AtK_Format like '@n%' then 2 else 0 end as Kind,
                   cast(AtK_ZListy as int) as FromList
            from CDN.AtrybutyKlasy where AtK_Nazwa in @names
            """;

        await using SqlConnection connection = await _db.OpenAsync(ct);
        foreach (string[] chunk in Batching.Chunks(names))
        {
            var rows = await connection.QueryAsync<(int Id, string Name, string Format, int Kind, int FromList)>(new CommandDefinition(sql, new { names = chunk }, cancellationToken: ct));
            foreach (var row in rows)
            {
                result[row.Name] = new AttributeClass
                {
                    Id = row.Id,
                    Name = row.Name,
                    Format = row.Format,
                    Kind = (AttributeKind)row.Kind,
                    FromList = row.FromList == 1,
                };
            }
        }

        var listClasses = result.Values.Where(c => c.FromList && c.Kind != AttributeKind.Flag).ToDictionary(c => c.Id);
        if (listClasses.Count > 0)
        {
            foreach (int[] chunk in Batching.Chunks(listClasses.Keys))
            {
                var values = await connection.QueryAsync<(int ClassId, string Value)>(new CommandDefinition(
                    "select AtW_AtKId, AtW_Wartosc from CDN.AtrybutyWartosci where AtW_AtKId in @ids",
                    new { ids = chunk },
                    cancellationToken: ct));
                foreach ((int classId, string value) in values)
                {
                    listClasses[classId].AllowedValues.Add(value.TrimEnd());
                }
            }
        }

        return result;
    }

    /// <summary>Existing attribute values: key <see cref="Batching.Key"/>(product, class) -> value.</summary>
    public async Task<Dictionary<long, string>> GetExistingValuesAsync(IEnumerable<int> productGids, IEnumerable<int> classIds, CancellationToken ct = default)
    {
        var result = new Dictionary<long, string>();
        List<int> gids = productGids.Where(g => g > 0).Distinct().ToList();
        List<int> classes = classIds.Distinct().ToList();
        if (gids.Count == 0 || classes.Count == 0)
        {
            return result;
        }

        await using SqlConnection connection = await _db.OpenAsync(ct);
        int chunkSize = Math.Max(1, Batching.MaxParametersPerQuery - classes.Count);
        foreach (int[] chunk in Batching.Chunks(gids, chunkSize))
        {
            var rows = await connection.QueryAsync<(int Gid, int ClassId, string Value)>(new CommandDefinition(
                "select Atr_ObiNumer, Atr_AtkId, Atr_Wartosc from CDN.Atrybuty with (nolock) where Atr_ObiTyp = 16 and Atr_AtkId in @classes and Atr_ObiNumer in @gids",
                new { classes, gids = chunk },
                cancellationToken: ct));
            foreach ((int gid, int classId, string value) in rows)
            {
                result[Batching.Key(gid, classId)] = value?.TrimEnd() ?? string.Empty;
            }
        }

        return result;
    }

    /// <summary>Updates the value of an existing product attribute.</summary>
    public async Task<int> UpdateValueAsync(int productGid, int classId, string value, CancellationToken ct = default)
    {
        await using SqlConnection connection = await _db.OpenAsync(ct);
        return await connection.ExecuteAsync(new CommandDefinition(
            "update CDN.Atrybuty set Atr_Wartosc = @value where Atr_ObiTyp = 16 and Atr_ObiNumer = @gid and Atr_AtkId = @classId",
            new { value, gid = productGid, classId },
            cancellationToken: ct));
    }
}
