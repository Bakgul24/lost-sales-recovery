using System.Collections.Concurrent;
using Dapper;
using LostSales.Core.Security;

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

    /// <summary>
    /// Checks a user name and password. Returns the user on success, null otherwise (unknown user and wrong password
    /// look the same to the caller). Records the login time on success.
    /// </summary>
    public async Task<AppUser?> AuthenticateAsync(string userName, string password, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        var row = await cn.QueryFirstOrDefaultAsync<CredentialRow>(
            "SELECT UserId, UserName, FullName, Role, PasswordHash FROM security.AppUser WHERE UserName = @userName", new { userName });

        // Verify against a dummy hash when the user doesn't exist, so response time doesn't reveal valid user names
        var ok = PasswordHasher.Verify(password, row?.PasswordHash ?? DummyHash) && row?.PasswordHash is not null;
        if (!ok) return null;

        await cn.ExecuteAsync("UPDATE security.AppUser SET LastLoginAt = SYSUTCDATETIME() WHERE UserId = @UserId", new { row!.UserId });
        return new AppUser(row.UserId, row.UserName, row.FullName, row.Role);
    }

    private static readonly string DummyHash = PasswordHasher.Hash(Guid.NewGuid().ToString());
    private sealed record CredentialRow(int UserId, string UserName, string FullName, string Role, string? PasswordHash);

    public async Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        return (await cn.QueryAsync<AppUser>("SELECT UserId, UserName, FullName, Role FROM security.AppUser ORDER BY UserId")).ToList();
    }
}
