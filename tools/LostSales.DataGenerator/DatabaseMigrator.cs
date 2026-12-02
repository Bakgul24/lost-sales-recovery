using DbUp;
using LostSales.Infrastructure.Data;

namespace LostSales.DataGenerator;

/// <summary>Applies the versioned SQL scripts in /database/migrations with DbUp.</summary>
public static class DatabaseMigrator
{
    public static void Run(string connectionString)
    {
        var scriptsPath = ConnectionStrings.FindUpwards(Path.Combine("database", "migrations"))
            ?? throw new DirectoryNotFoundException("database/migrations not found");

        EnsureDatabase.For.SqlDatabase(connectionString);

        var upgrader = DeployChanges.To
            .SqlDatabase(connectionString)
            .WithScriptsFromFileSystem(scriptsPath)
            .WithTransactionPerScript()
            .LogToConsole()
            .Build();

        var result = upgrader.PerformUpgrade();
        if (!result.Successful)
            throw new InvalidOperationException($"Migration failed: {result.Error.Message}", result.Error);
    }
}
