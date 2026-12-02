using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using LostSales.Infrastructure.Data;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace LostSales.Api.Auth;

public sealed class JwtOptions
{
    public const string Issuer = "lost-sales-api";
    public const string Audience = "lost-sales-clients";

    /// <summary>Token lifetime; one working day.</summary>
    public TimeSpan Lifetime { get; init; } = TimeSpan.FromHours(8);

    public required SymmetricSecurityKey SigningKey { get; init; }

    /// <summary>
    /// HMAC key from LSR_JWT_KEY (environment variable or .env). If it is missing, a random key is generated,
    /// which is fine for a demo but signs everyone out whenever the API restarts.
    /// </summary>
    public static JwtOptions FromEnvironment(ILogger logger)
    {
        var configured = ConnectionStrings.LocalSecret("LSR_JWT_KEY");
        byte[] key;
        if (configured is { Length: >= 32 })
            key = Encoding.UTF8.GetBytes(configured);
        else
        {
            key = RandomNumberGenerator.GetBytes(64);
            logger.LogWarning("LSR_JWT_KEY is not set (or shorter than 32 characters); using a random signing key. Tokens will not survive an API restart.");
        }
        return new JwtOptions { SigningKey = new SymmetricSecurityKey(key) };
    }

    public TokenValidationParameters ValidationParameters() => new()
    {
        ValidIssuer = Issuer,
        ValidAudience = Audience,
        IssuerSigningKey = SigningKey,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ClockSkew = TimeSpan.FromMinutes(1),
        NameClaimType = JwtRegisteredClaimNames.Name,
        RoleClaimType = "role",
    };
}

public sealed record IssuedToken(string AccessToken, DateTime ExpiresAt);

/// <summary>Issues signed JWTs carrying the user id, user name, display name and role.</summary>
public sealed class TokenService(JwtOptions options, TimeProvider clock)
{
    public const string FullNameClaim = "full_name";

    public IssuedToken Issue(AppUser user)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now + options.Lifetime;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = JwtOptions.Issuer,
            Audience = JwtOptions.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(options.SigningKey, SecurityAlgorithms.HmacSha256),
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.UserId.ToString()),
                new Claim(JwtRegisteredClaimNames.Name, user.UserName),
                new Claim(FullNameClaim, user.FullName),
                new Claim("role", user.Role),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            ]),
        });
        return new IssuedToken(token, expires);
    }
}
