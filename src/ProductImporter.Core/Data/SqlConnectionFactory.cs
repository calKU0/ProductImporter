using Microsoft.Data.SqlClient;

namespace ProductImporter.Core.Data;

public interface IDbConnectionFactory
{
    /// <summary>Database name (for display).</summary>
    string DatabaseName { get; }

    Task<SqlConnection> OpenAsync(CancellationToken cancellationToken = default);
}

public sealed class SqlConnectionFactory : IDbConnectionFactory
{
    private readonly string _connectionString;

    public SqlConnectionFactory(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
        DatabaseName = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
    }

    public string DatabaseName { get; }

    /// <summary>
    /// Builds the connection string: server and credentials from configuration, database name from the XL session
    /// (or <paramref name="databaseOverride"/>, if provided).
    /// </summary>
    public static string BuildConnectionString(string baseConnectionString, string? database, string? databaseOverride = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseConnectionString);
        var builder = new SqlConnectionStringBuilder(baseConnectionString)
        {
            ApplicationName = "Product Importer",
            MultipleActiveResultSets = false,
        };

        string? db = string.IsNullOrWhiteSpace(databaseOverride) ? database : databaseOverride;
        if (!string.IsNullOrWhiteSpace(db))
        {
            builder.InitialCatalog = db;
        }

        if (string.IsNullOrWhiteSpace(builder.InitialCatalog))
        {
            throw new InvalidOperationException("The database name could not be determined (missing from both the XL session and the configuration).");
        }

        return builder.ConnectionString;
    }

    public async Task<SqlConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }
}
