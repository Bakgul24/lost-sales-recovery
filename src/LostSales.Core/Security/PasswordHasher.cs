using System.Security.Cryptography;

namespace LostSales.Core.Security;

/// <summary>
/// Salted PBKDF2-SHA256 password hashes. Stored format: <c>v1.{iterations}.{salt}.{hash}</c> (Base64),
/// so the work factor can be raised later without breaking existing hashes.
/// </summary>
public static class PasswordHasher
{
    private const int SaltBytes = 16, HashBytes = 32, DefaultIterations = 210_000;

    public static string Hash(string password, int iterations = DefaultIterations)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, HashBytes);
        return $"v1.{iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string? stored)
    {
        var parts = stored?.Split('.');
        if (parts is not ["v1", var iter, var saltB64, var hashB64] || !int.TryParse(iter, out var iterations) || iterations < 1)
            return false;

        try
        {
            var expected = Convert.FromBase64String(hashB64);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(saltB64), iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
