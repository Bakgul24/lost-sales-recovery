using System.Data;
using Microsoft.Data.SqlClient;

namespace LostSales.DataGenerator.Seed;

/// <summary>SqlBulkCopy wrapper. Seeding takes a table lock for speed; the live stream does not, so the API keeps reading.</summary>
internal static class BulkWriter
{
    public static void Write(SqlConnection cn, string table, DataTable data, bool tableLock = true)
    {
        if (data.Rows.Count == 0) return;
        using var bulk = new SqlBulkCopy(cn, tableLock ? SqlBulkCopyOptions.TableLock : SqlBulkCopyOptions.Default, null)
        {
            DestinationTableName = table,
            BatchSize = 50_000,
            BulkCopyTimeout = 600,
        };
        foreach (DataColumn c in data.Columns) bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);
        bulk.WriteToServer(data);
    }
}
