using LostSales.Infrastructure.Data;

namespace LostSales.Api.Auth;

/// <summary>
/// Demo authentication, kept deliberately simple:
///   X-Api-Key: &lt;service key&gt;   -> system identity (schedulers, integrations)
///   X-User: &lt;user name&gt;         -> application user; SQL row-level security filters their data
/// In production this would be replaced by Entra ID / OIDC with the same user-to-store mapping.
/// </summary>
public sealed class CallerIdentityMiddleware(RequestDelegate next, IConfiguration config)
{
    public const string ItemKey = "lsr.caller";
    private static readonly string[] PublicPrefixes = ["/health", "/openapi", "/scalar", "/api/users"];

    public async Task InvokeAsync(HttpContext http, UserDirectory users)
    {
        if (PublicPrefixes.Any(p => http.Request.Path.StartsWithSegments(p)))
        {
            await next(http);
            return;
        }

        var serviceKey = config["Api:ServiceKey"];
        if (!string.IsNullOrEmpty(serviceKey) && http.Request.Headers["X-Api-Key"] == serviceKey)
        {
            http.Items[ItemKey] = new Caller(UserContext.System, "system", "System");
            await next(http);
            return;
        }

        var userName = http.Request.Headers["X-User"].ToString();
        var user = string.IsNullOrWhiteSpace(userName) ? null : await users.FindAsync(userName, http.RequestAborted);
        if (user is null)
        {
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await http.Response.WriteAsJsonAsync(new { error = "Send X-User (e.g. hq.admin) or X-Api-Key." });
            return;
        }

        http.Items[ItemKey] = new Caller(UserContext.ForUser(user.UserId), user.UserName, user.Role);
        await next(http);
    }
}

public sealed record Caller(UserContext Context, string UserName, string Role);

public static class HttpContextCallerExtensions
{
    public static Caller Caller(this HttpContext http) =>
        http.Items[CallerIdentityMiddleware.ItemKey] as Caller
        ?? throw new InvalidOperationException("Caller not resolved");
}
