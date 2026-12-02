namespace LostSales.Infrastructure.Data;

/// <summary>
/// Resolves the SQL Server connection string.
/// Order: LSR_CONNECTION environment variable, then the repo-root .env file used by docker-compose.
/// </summary>
public static class ConnectionStrings
{
    public const string DatabaseName = "LostSales";

    public static string Resolve(string? configured = null)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return configured;

        var fromEnv = Environment.GetEnvironmentVariable("LSR_CONNECTION");
        if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv;

        var envFile = FindUpwards(".env")
            ?? throw new InvalidOperationException(
                "No connection string. Set LSR_CONNECTION or create .env from .env.example.");

        var values = File.ReadAllLines(envFile)
            .Where(l => l.Contains('=') && !l.TrimStart().StartsWith('#'))
            .Select(l => l.Split('=', 2))
            .ToDictionary(p => p[0].Trim(), p => p[1].Trim());

        var port = values.GetValueOrDefault("MSSQL_PORT", "14333");
        var password = values["MSSQL_SA_PASSWORD"];
        return $"Server=localhost,{port};Database={DatabaseName};User Id=sa;Password={password};" +
               "TrustServerCertificate=True;Encrypt=True";
    }

    public static string? FindUpwards(string relativePath)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate) || Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}
