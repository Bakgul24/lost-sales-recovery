using System.Security.Claims;
using LostSales.Infrastructure.Data;
using Microsoft.IdentityModel.JsonWebTokens;

namespace LostSales.Api.Auth;

/// <summary>
/// Resolves who is calling, after JWT bearer authentication has run:
///   Authorization: Bearer &lt;token&gt;  -> application user from POST /api/auth/login; row-level security filters their data
///   X-Api-Key: &lt;service key&gt;        -> system identity (schedulers, integrations)
/// Everything except the public paths below requires one of the two.
/// </summary>
public sealed class CallerIdentityMiddleware(RequestDelegate next, IConfiguration config)
{
    public const string ItemKey = "lsr.caller";
    private static readonly string[] PublicPrefixes = ["/health", "/openapi", "/scalar", "/api/auth/login"];

    public async Task InvokeAsync(HttpContext http)
    {
        if (PublicPrefixes.Any(p => http.Request.Path.StartsWithSegments(p)))
        {
            await next(http);
            return;
        }

        var serviceKey = ConnectionStrings.LocalSecret("LSR_SERVICE_KEY") ?? config["Api:ServiceKey"];
        if (!string.IsNullOrEmpty(serviceKey) && http.Request.Headers["X-Api-Key"] == serviceKey)
        {
            http.Items[ItemKey] = new Caller(UserContext.System, "system", "System");
            await next(http);
            return;
        }

        var principal = http.User;
        if (principal.Identity?.IsAuthenticated == true
            && int.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId)
            && principal.FindFirstValue(JwtRegisteredClaimNames.Name) is { } userName
            && principal.FindFirstValue("role") is { } role)
        {
            http.Items[ItemKey] = new Caller(UserContext.ForUser(userId), userName, role);
            await next(http);
            return;
        }

        http.Response.StatusCode = StatusCodes.Status401Unauthorized;
        http.Response.Headers.WWWAuthenticate = "Bearer";
        await http.Response.WriteAsJsonAsync(new { error = "Sign in with POST /api/auth/login and send Authorization: Bearer <token>." });
    }
}

public sealed record Caller(UserContext Context, string UserName, string Role);

public static class HttpContextCallerExtensions
{
    public static Caller Caller(this HttpContext http) =>
        http.Items[CallerIdentityMiddleware.ItemKey] as Caller
        ?? throw new InvalidOperationException("Caller not resolved");
}
