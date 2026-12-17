using Dapper;
using Microsoft.Data.SqlClient;

namespace ProductImporter.Core.Data;

/// <summary>Language from the XL "Języki" dictionary (CDN.Slowniki).</summary>
/// <param name="Id">SLW_ID - the TLM_Jezyk value.</param>
/// <param name="Name">Polish name, e.g. "angielski".</param>
/// <param name="Culture">Culture, e.g. "en-GB".</param>
public sealed record XlLanguage(int Id, string Name, string Culture);

public sealed class LanguageRepository
{
    private readonly IDbConnectionFactory _db;

    public LanguageRepository(IDbConnectionFactory db)
    {
        DapperSetup.EnsureInitialized();
        _db = db;
    }

    public async Task<IReadOnlyList<XlLanguage>> GetLanguagesAsync(CancellationToken ct = default)
    {
        await using SqlConnection connection = await _db.OpenAsync(ct);
        var rows = await connection.QueryAsync<(int Id, string Name, string Culture)>(new CommandDefinition(
            "select SLW_ID, rtrim(SLW_WartoscS), rtrim(isnull(SLW_WartoscS1, '')) from CDN.Slowniki where SLW_Kategoria = 'Języki' order by SLW_ID",
            cancellationToken: ct));
        return rows.Select(r => new XlLanguage(r.Id, r.Name, r.Culture)).ToList();
    }
}
