using System.Security.Cryptography;

namespace MessagingServer.Services;

/// <summary>
/// Creates and verifies salted PBKDF2-SHA256 password hashes.
/// </summary>
public static class PasswordHashing
{
    private const int Iterations = 600_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    /// <summary>
    /// Hashes a password using a fresh cryptographically random salt.
    /// </summary>
    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return $"{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    /// <summary>
    /// Verifies a password against a previously generated salted hash.
    /// </summary>
    public static bool Verify(string password, string? encodedHash)
    {
        if (string.IsNullOrEmpty(encodedHash)) return false;

        var parts = encodedHash.Split('.', 2);
        if (parts.Length != 2) return false;

        try
        {
            var salt = Convert.FromBase64String(parts[0]);
            var expected = Convert.FromBase64String(parts[1]);
            if (salt.Length != SaltSize || expected.Length != HashSize) return false;

            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
