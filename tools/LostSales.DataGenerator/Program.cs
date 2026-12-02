using System.Diagnostics;
using LostSales.DataGenerator;
using LostSales.DataGenerator.Live;
using LostSales.DataGenerator.Seed;
using LostSales.Infrastructure.Data;
using Microsoft.Data.SqlClient;

// Usage:
//   dotnet run --project tools/LostSales.DataGenerator -- migrate
//   dotnet run --project tools/LostSales.DataGenerator -- seed [days]
//   dotnet run --project tools/LostSales.DataGenerator -- reset [days]   (drop DB, migrate, seed)
//   dotnet run --project tools/LostSales.DataGenerator -- stream [minutes] (play the next business day live, default 3 min)
//   dotnet run --project tools/LostSales.DataGenerator -- demo-passwords  (set the demo password on existing users)

Console.OutputEncoding = System.Text.Encoding.UTF8;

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
    case "demo-passwords":
    {
        using var cn = new SqlConnection(cs);
        cn.Open();
        Console.WriteLine($"Demo password set for {RetailSimulator.SetDemoPasswords(cn)} users");
        break;
    }
    case "stream":
    {
        var minutes = args.Length > 1 && double.TryParse(args[1], System.Globalization.CultureInfo.InvariantCulture, out var m) ? m : 3;
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        await new LiveEventStream(cs, minutes).RunAsync(cts.Token);
        break;
    }
    default:
        Console.WriteLine("Commands: migrate | seed [days] | reset [days] | stream [minutes] | demo-passwords");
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
