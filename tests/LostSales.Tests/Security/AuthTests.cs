using System.Security.Cryptography;
using LostSales.Api.Auth;
using LostSales.Core.Security;
using LostSales.Infrastructure.Data;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace LostSales.Tests.Security;

public class PasswordHasherTests
{
    [Fact]
    public void Correct_password_verifies_and_wrong_one_does_not()
    {
        var hash = PasswordHasher.Hash("Demo2026!", iterations: 1_000);

        Assert.True(PasswordHasher.Verify("Demo2026!", hash));
        Assert.False(PasswordHasher.Verify("demo2026!", hash));
        Assert.DoesNotContain("Demo2026!", hash);
    }

    [Fact]
    public void Same_password_gets_a_different_salt_each_time() =>
        Assert.NotEqual(PasswordHasher.Hash("x", 1_000), PasswordHasher.Hash("x", 1_000));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("plain-text")]
    [InlineData("v1.abc.salt.hash")]
    [InlineData("v1.1000.not-base64!.x")]
    public void Malformed_hashes_never_verify(string? stored) => Assert.False(PasswordHasher.Verify("x", stored));
}

public class TokenServiceTests
{
    private static readonly JwtOptions Options = new() { SigningKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(64)) };
    private static readonly AppUser User = new(3, "magaza.kizilay", "Ankara Kızılay Mağaza Müdürü", "StoreManager");

    private static async Task<TokenValidationResult> Validate(string token, JwtOptions options, TimeProvider clock)
    {
        var parameters = options.ValidationParameters();
        parameters.LifetimeValidator = (nb, exp, _, _) => clock.GetUtcNow().UtcDateTime is var now && now >= nb && now < exp;
        return await new JsonWebTokenHandler().ValidateTokenAsync(token, parameters);
    }

    [Fact]
    public async Task Issued_token_carries_the_user_id_used_by_row_level_security()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var token = new TokenService(Options, clock).Issue(User);

        var result = await Validate(token.AccessToken, Options, clock);

        Assert.True(result.IsValid);
        Assert.Equal("3", result.ClaimsIdentity.FindFirst(JwtRegisteredClaimNames.Sub)?.Value);
        Assert.Equal("magaza.kizilay", result.ClaimsIdentity.Name);
        Assert.Equal("StoreManager", result.ClaimsIdentity.FindFirst("role")?.Value);
        Assert.Equal(clock.GetUtcNow().UtcDateTime.AddHours(8), token.ExpiresAt);
    }

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var forged = new TokenService(new JwtOptions { SigningKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(64)) }, clock).Issue(User);

        Assert.False((await Validate(forged.AccessToken, Options, clock)).IsValid);
    }

    [Fact]
    public async Task Token_expires_after_its_lifetime()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var token = new TokenService(Options, clock).Issue(User);

        clock.Advance(TimeSpan.FromHours(8) + TimeSpan.FromMinutes(1));

        Assert.False((await Validate(token.AccessToken, Options, clock)).IsValid);
    }

    [Fact]
    public async Task Tampered_payload_is_rejected()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var parts = new TokenService(Options, clock).Issue(User).AccessToken.Split('.');
        // Swap in a payload claiming another user id; the signature no longer matches
        var payload = Base64UrlEncoder.Encode("""{"sub":"1","name":"hq.admin","role":"HQ","iss":"lost-sales-api","aud":"lost-sales-clients"}""");

        Assert.False((await Validate($"{parts[0]}.{payload}.{parts[2]}", Options, clock)).IsValid);
    }
}
