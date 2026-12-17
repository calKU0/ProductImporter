using System.Text.Json;
using Dapper;
using ProductImporter.Core.Configuration;
using ProductImporter.Core.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace ProductImporter.Tests.Integration;

/// <summary>
/// Access to the XL test database. Connection string: environment variable PRODUCTIMPORTER_TEST_CONNECTION
/// or src/ProductImporter.App/appsettings.local.json + database CDNXL_TESTOWA_2014.
/// Tests refuse to run against a database whose name does not contain "TESTOWA".
/// </summary>
public sealed class TestDatabase
{
    public const string DefaultDatabase = "CDNXL_TESTOWA_2014";

    private static readonly Lazy<TestDatabase?> Shared = new(Create);

    private TestDatabase(string connectionString)
    {
        ConnectionString = connectionString;
        Factory = new SqlConnectionFactory(connectionString);
    }

    public string ConnectionString { get; }

    public IDbConnectionFactory Factory { get; }

    public IOptions<ProductImporterOptions> Options { get; } = Microsoft.Extensions.Options.Options.Create(new ProductImporterOptions());

    /// <summary>The test database, or the test is skipped when it is unavailable.</summary>
    public static TestDatabase Require()
    {
        TestDatabase? db = Shared.Value;
        if (db is null)
        {
            Assert.Skip("No connection to the test database (PRODUCTIMPORTER_TEST_CONNECTION or appsettings.local.json).");
        }

        return db;
    }

    public async Task<SqlConnection> OpenAsync() => await Factory.OpenAsync();

    public async Task<T> ScalarAsync<T>(string sql, object? param = null)
    {
        await using SqlConnection connection = await OpenAsync();
        return await connection.ExecuteScalarAsync<T>(sql, param) ?? default!;
    }

    public async Task ExecuteAsync(string sql, object? param = null)
    {
        await using SqlConnection connection = await OpenAsync();
        await connection.ExecuteAsync(sql, param);
    }

    private static TestDatabase? Create()
    {
        string? connectionString = Environment.GetEnvironmentVariable("PRODUCTIMPORTER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            string? baseConnection = ReadLocalSettings();
            if (baseConnection is null)
            {
                return null;
            }

            connectionString = SqlConnectionFactory.BuildConnectionString(baseConnection, DefaultDatabase);
        }

        string database = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        if (!database.Contains("TESTOWA", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Integration tests may only run against a test database (got: {database}).");
        }

        try
        {
            using var connection = new SqlConnection(connectionString);
            connection.Open();
        }
        catch (SqlException)
        {
            return null;
        }

        return new TestDatabase(connectionString);
    }

    private static string? ReadLocalSettings()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "src", "ProductImporter.App", "appsettings.local.json");
            if (File.Exists(candidate))
            {
                using JsonDocument json = JsonDocument.Parse(File.ReadAllText(candidate), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
                return json.RootElement.TryGetProperty("Database", out JsonElement db) && db.TryGetProperty("ConnectionString", out JsonElement cs)
                    ? cs.GetString()
                    : null;
            }
        }

        return null;
    }
}
