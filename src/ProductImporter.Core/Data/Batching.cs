namespace ProductImporter.Core.Data;

internal static class Batching
{
    /// <summary>SQL Server accepts at most 2100 parameters - Dapper expands a list into separate parameters.</summary>
    public const int MaxParametersPerQuery = 2000;

    public static IEnumerable<T[]> Chunks<T>(IEnumerable<T> source, int size = MaxParametersPerQuery) => source.Chunk(size);

    public static List<string> DistinctNonEmpty(IEnumerable<string> values) =>
        values.Where(v => !string.IsNullOrEmpty(v)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Unique key (product, attribute class).</summary>
    public static long Key(int a, int b) => ((long)a << 32) | (uint)b;

    /// <summary>Time in XL format - seconds since 1990-01-01.</summary>
    public const string XlNowSql = "DATEDIFF(s, CONVERT(datetime, '1990-01-01', 120), GETDATE())";
}
