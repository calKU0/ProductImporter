using System.Data;
using Dapper;

namespace ProductImporter.Core.Data;

internal static class DapperSetup
{
    private static int _initialized;

    /// <summary>
    /// XL text columns are varchar. nvarchar parameters (the Dapper default) force a column conversion
    /// and a full table scan instead of an index seek - so strings are sent as varchar.
    /// </summary>
    public static void EnsureInitialized()
    {
        if (Interlocked.Exchange(ref _initialized, 1) == 0)
        {
            SqlMapper.AddTypeMap(typeof(string), DbType.AnsiString);
        }
    }
}
