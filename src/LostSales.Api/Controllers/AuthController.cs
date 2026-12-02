using LostSales.Api.Auth;
using LostSales.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LostSales.Api.Controllers;

public sealed record LoginRequest(string UserName, string Password);
public sealed record LoginResponse(string AccessToken, DateTime ExpiresAt, UserInfo User);
public sealed record UserInfo(string UserName, string FullName, string Role);

/// <summary>Sign-in. Returns a bearer token; row-level security uses the user id inside it.</summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController(UserDirectory users, TokenService tokens, ILogger<AuthController> logger) : ControllerBase
{
    /// <summary>Exchange user name and password for an 8-hour JWT. Limited to 5 attempts per minute per IP.</summary>
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.UserName) || string.IsNullOrEmpty(request.Password) || request.Password.Length > 200)
            return Unauthorized(new { error = "Kullanıcı adı veya parola hatalı." });

        var user = await users.AuthenticateAsync(request.UserName.Trim(), request.Password, ct);
        if (user is null)
        {
            logger.LogWarning("Failed login for {UserName} from {Ip}", request.UserName, HttpContext.Connection.RemoteIpAddress);
            return Unauthorized(new { error = "Kullanıcı adı veya parola hatalı." });
        }

        var token = tokens.Issue(user);
        logger.LogInformation("{UserName} signed in", user.UserName);
        return new LoginResponse(token.AccessToken, token.ExpiresAt, new UserInfo(user.UserName, user.FullName, user.Role));
    }

    /// <summary>Who the current token belongs to.</summary>
    [HttpGet("me")]
    public UserInfo Me()
    {
        var caller = HttpContext.Caller();
        return new UserInfo(caller.UserName, User.FindFirst(TokenService.FullNameClaim)?.Value ?? caller.UserName, caller.Role);
    }
}
