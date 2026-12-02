using System.Diagnostics;
using LostSales.DataGenerator;
using LostSales.DataGenerator.Seed;
using LostSales.Infrastructure.Data;
using Microsoft.Data.SqlClient;

// Usage:
//   dotnet run --project tools/LostSales.DataGenerator -- migrate
//   dotnet run --project tools/LostSales.DataGenerator -- seed [days]
//   dotnet run --project tools/LostSales.DataGenerator -- reset [days]   (drop DB, migrate, seed)

var command = args.FirstOrDefault() ?? "help";
var days = args.Length > 1 && int.TryParse(args[1], out var d) ? d : 120;
var cs = ConnectionStrings.Resolve();
var sw = Stopwatch.StartNew();

switch (command)
{
    case "migrate":
        DatabaseMigrator.Run(cs);
        break;
    case "seed":
        new RetailSimulator(cs, days).Run();
        break;
    case "reset":
        DropDatabase(cs);
        DatabaseMigrator.Run(cs);
        new RetailSimulator(cs, days).Run();
        break;
    default:
        Console.WriteLine("Commands: migrate | seed [days] | reset [days]");
        return 1;
}

Console.WriteLine($"Finished '{command}' in {sw.Elapsed.TotalSeconds:F1}s");
return 0;

static void DropDatabase(string cs)
{
    var builder = new SqlConnectionStringBuilder(cs);
    var db = builder.InitialCatalog;
    builder.InitialCatalog = "master";
    using var cn = new SqlConnection(builder.ConnectionString);
    cn.Open();
    using var cmd = cn.CreateCommand();
    cmd.CommandText = $"""
        IF DB_ID('{db}') IS NOT NULL
        BEGIN
            ALTER DATABASE [{db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
            DROP DATABASE [{db}];
        END
        """;
    cmd.ExecuteNonQuery();
    Console.WriteLine($"Dropped database {db}");
}
