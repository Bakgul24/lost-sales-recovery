using System.Collections.Concurrent;
using Dapper;

namespace LostSales.Infrastructure.Data;

public sealed record AppUser(int UserId, string UserName, string FullName, string Role);

/// <summary>Resolves application users (cached; the user table changes rarely).</summary>
public sealed class UserDirectory(SqlConnectionFactory factory)
{
    private readonly ConcurrentDictionary<string, AppUser?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public async Task<AppUser?> FindAsync(string userName, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(userName, out var cached)) return cached;

        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        var user = await cn.QueryFirstOrDefaultAsync<AppUser>(
            "SELECT UserId, UserName, FullName, Role FROM security.AppUser WHERE UserName = @userName", new { userName });
        return _cache[userName] = user;
    }

    public async Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        return (await cn.QueryAsync<AppUser>("SELECT UserId, UserName, FullName, Role FROM security.AppUser ORDER BY UserId")).ToList();
    }
}
