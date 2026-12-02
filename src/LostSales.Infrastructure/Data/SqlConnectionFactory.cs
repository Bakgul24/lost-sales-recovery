using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace LostSales.Infrastructure.Data;

/// <summary>Who is asking. Drives SQL Server row-level security through SESSION_CONTEXT.</summary>
public sealed record UserContext(int? UserId, bool IsSystem)
{
    public static readonly UserContext System = new(null, true);
    public static UserContext ForUser(int userId) => new(userId, false);
}

public sealed class SqlConnectionFactory(string connectionString)
{
    /// <summary>
    /// Opens a connection and stamps it with the caller's identity (read-only for the session),
    /// so row-level security filters every query on this connection.
    /// </summary>
    public async Task<SqlConnection> OpenAsync(UserContext user, CancellationToken ct = default)
    {
        var cn = new SqlConnection(connectionString);
        await cn.OpenAsync(ct);

        if (user.IsSystem)
            await cn.ExecuteAsync("EXEC sp_set_session_context @key = N'IsSystem', @value = 1, @read_only = 1;");
        else if (user.UserId is { } id)
            await cn.ExecuteAsync("EXEC sp_set_session_context @key = N'UserId', @value = @id, @read_only = 1;", new { id });

        return cn;
    }
}
