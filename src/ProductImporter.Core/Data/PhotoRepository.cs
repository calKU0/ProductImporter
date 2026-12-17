using Dapper;
using System.Data;
using Microsoft.Data.SqlClient;

namespace ProductImporter.Core.Data;

/// <summary>Result of the dbo.DodajZdjecieDoTowaru procedure.</summary>
public sealed record AddPhotoResult(int ReturnCode, int? DabId)
{
    public bool Success => ReturnCode == 0 && DabId is not null;

    public string Describe() => ReturnCode switch
    {
        0 => "OK",
        -1 => "missing product data or file extension (code -1)",
        -2 => "SQL error in the procedure (code -2)",
        -4 => "failed to save the attachment (code -4)",
        _ => $"code {ReturnCode}",
    };
}

/// <summary>Where the photo should be visible: B2B (DAB_PKPrawa) and/or API (DAB_eSklep).</summary>
public readonly record struct PhotoTargets(bool ForB2B, bool ForApi);

public sealed class PhotoRepository
{
    private const string MissingParametersMessage =
        "The dbo.DodajZdjecieDoTowaru procedure does not support the @zdjecieB2B / @zdjecieApi parameters. " +
        "Update the procedure on this database (optional parameters @zdjecieB2B bit = NULL, @zdjecieApi bit = NULL - backward-compatible change).";

    private bool? _procedureSupportsTargets;

    private readonly IDbConnectionFactory _db;

    public PhotoRepository(IDbConnectionFactory db)
    {
        _db = db;
    }

    /// <summary>XL binary data type used by the dbo.DodajZdjecieDoTowaru procedure (product photo).</summary>
    public const int PhotoTypeId = 342;

    /// <summary>Products (among those given) that already have photos.</summary>
    public async Task<HashSet<int>> GetProductsWithPhotosAsync(IEnumerable<int> productGids, CancellationToken ct = default)
    {
        var result = new HashSet<int>();
        List<int> gids = productGids.Where(g => g > 0).Distinct().ToList();
        if (gids.Count == 0)
        {
            return result;
        }

        DapperSetup.EnsureInitialized();
        await using SqlConnection connection = await _db.OpenAsync(ct);
        foreach (int[] chunk in Batching.Chunks(gids))
        {
            IEnumerable<int> rows = await connection.QueryAsync<int>(new CommandDefinition(
                """
                select distinct o.DAO_ObiNumer from CDN.DaneObiekty o
                join CDN.DaneBinarne b on b.DAB_ID = o.DAO_DABId
                where o.DAO_ObiTyp = 16 and o.DAO_ObiNumer in @gids and b.DAB_TypId = @typ
                """,
                new { gids = chunk, typ = PhotoTypeId },
                cancellationToken: ct));
            result.UnionWith(rows);
        }

        return result;
    }

    /// <summary>
    /// Removes photos (only type <see cref="PhotoTypeId"/>, other attachments are kept) from the given products.
    /// Binary data is deleted only when it is not attached to another object.
    /// </summary>
    public async Task<int> DeletePhotosAsync(IEnumerable<int> productGids, CancellationToken ct = default)
    {
        List<int> gids = productGids.Where(g => g > 0).Distinct().ToList();
        if (gids.Count == 0)
        {
            return 0;
        }

        const string sql = """
            declare @dab table (id int primary key);
            insert into @dab (id)
            select distinct o.DAO_DABId from CDN.DaneObiekty o
            join CDN.DaneBinarne b on b.DAB_ID = o.DAO_DABId
            where o.DAO_ObiTyp = 16 and o.DAO_ObiNumer in @gids and b.DAB_TypId = @typ;

            delete o from CDN.DaneObiekty o
            where o.DAO_ObiTyp = 16 and o.DAO_ObiNumer in @gids and o.DAO_DABId in (select id from @dab);
            declare @links int = @@ROWCOUNT;

            delete b from CDN.DaneBinarne b
            where b.DAB_ID in (select id from @dab)
              and not exists (select 1 from CDN.DaneObiekty o where o.DAO_DABId = b.DAB_ID);

            select @links;
            """;

        DapperSetup.EnsureInitialized();
        int deleted = 0;
        await using SqlConnection connection = await _db.OpenAsync(ct);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(ct);
        foreach (int[] chunk in Batching.Chunks(gids))
        {
            deleted += await connection.ExecuteScalarAsync<int>(new CommandDefinition(sql, new { gids = chunk, typ = PhotoTypeId }, transaction, cancellationToken: ct));
        }

        await transaction.CommitAsync(ct);
        return deleted;
    }

    /// <summary>
    /// Whether the product already has an identical photo (same bytes) with the same B2B / API flags -
    /// guards against duplicates when the import is run again.
    /// </summary>
    public async Task<bool> ExistsAsync(int productGid, byte[] data, PhotoTargets targets, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        byte[] hash = System.Security.Cryptography.SHA256.HashData(data);

        await using SqlConnection connection = await _db.OpenAsync(ct);
        await using var command = new SqlCommand(
            """
            select count(*) from CDN.DaneObiekty o
            join CDN.DaneBinarne b on b.DAB_ID = o.DAO_DABId
            where o.DAO_ObiTyp = 16 and o.DAO_ObiNumer = @gid and b.DAB_TypId = @typ
              and b.DAB_PKPrawa = @b2b and b.DAB_eSklep = @api and datalength(b.DAB_Dane) = @len
              and HASHBYTES('SHA2_256', cast(b.DAB_Dane as varbinary(max))) = @hash
            """,
            connection);
        command.Parameters.Add("@gid", SqlDbType.Int).Value = productGid;
        command.Parameters.Add("@typ", SqlDbType.Int).Value = PhotoTypeId;
        command.Parameters.Add("@b2b", SqlDbType.Bit).Value = targets.ForB2B;
        command.Parameters.Add("@api", SqlDbType.Bit).Value = targets.ForApi;
        command.Parameters.Add("@len", SqlDbType.BigInt).Value = (long)data.Length;
        command.Parameters.Add("@hash", SqlDbType.VarBinary, 32).Value = hash;
        return Convert.ToInt32(await command.ExecuteScalarAsync(ct)) > 0;
    }

    /// <summary>Saves a photo (file bytes) as a product attachment using the dbo.DodajZdjecieDoTowaru procedure.</summary>
    public async Task<AddPhotoResult> AddAsync(int productGid, byte[] data, string extension, PhotoTargets targets, string operatorIdent, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);

        await using SqlConnection connection = await _db.OpenAsync(ct);
        await EnsureProcedureSupportsTargetsAsync(connection, ct);
        await using var command = new SqlCommand("dbo.DodajZdjecieDoTowaru", connection)
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = 120,
        };

        command.Parameters.Add("@twrId", SqlDbType.Int).Value = productGid;
        command.Parameters.Add("@zalacznikDane", SqlDbType.VarBinary, -1).Value = data;
        command.Parameters.Add("@zalacznikRozszerzenie", SqlDbType.VarChar, 29).Value = extension.TrimStart('.');
        command.Parameters.Add("@logo", SqlDbType.Bit).Value = true; // without the "-bez-logo" suffix; visibility is set by the flags below
        command.Parameters.Add("@zdjecieB2B", SqlDbType.Bit).Value = targets.ForB2B;
        command.Parameters.Add("@zdjecieApi", SqlDbType.Bit).Value = targets.ForApi;
        command.Parameters.Add("@operator", SqlDbType.VarChar, 15).Value = operatorIdent ?? string.Empty;
        SqlParameter dabId = command.Parameters.Add("@DabId", SqlDbType.Int);
        dabId.Direction = ParameterDirection.Output;
        SqlParameter returnValue = command.Parameters.Add("@ret", SqlDbType.Int);
        returnValue.Direction = ParameterDirection.ReturnValue;

        await command.ExecuteNonQueryAsync(ct);

        int? id = dabId.Value is int value ? value : null;
        return new AddPhotoResult((int)returnValue.Value, id);
    }

    /// <summary>A readable error when the database still has the old version of the procedure.</summary>
    private async Task EnsureProcedureSupportsTargetsAsync(SqlConnection connection, CancellationToken ct)
    {
        if (_procedureSupportsTargets is null)
        {
            await using var check = new SqlCommand(
                "select count(*) from sys.parameters where object_id = OBJECT_ID('dbo.DodajZdjecieDoTowaru') and name in ('@zdjecieB2B', '@zdjecieApi')",
                connection);
            _procedureSupportsTargets = Convert.ToInt32(await check.ExecuteScalarAsync(ct)) == 2;
        }

        if (_procedureSupportsTargets == false)
        {
            throw new InvalidOperationException(MissingParametersMessage);
        }
    }
}
