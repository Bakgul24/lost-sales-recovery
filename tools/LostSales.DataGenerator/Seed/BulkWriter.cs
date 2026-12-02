using System.Data;
using Microsoft.Data.SqlClient;

namespace LostSales.DataGenerator.Seed;

internal static class BulkWriter
{
    public static void Write(SqlConnection cn, string table, DataTable data)
    {
        if (data.Rows.Count == 0) return;
        using var bulk = new SqlBulkCopy(cn, SqlBulkCopyOptions.TableLock, null)
        {
            DestinationTableName = table,
            BatchSize = 50_000,
            BulkCopyTimeout = 600,
        };
        foreach (DataColumn c in data.Columns) bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);
        bulk.WriteToServer(data);
    }
}
