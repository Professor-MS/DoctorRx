using System;
using System.Security.Cryptography;
using System.Text;

namespace DoctorRx.Application.Services;

/// <summary>
/// PBKDF2-HMAC-SHA256 PIN and recovery-code hashing with constant-time verification
/// and growing failed-attempt lockout delays.
/// </summary>
public static class PinHasher
{
    public const int DefaultIterations = 600_000;
    public const int SaltSizeBytes = 16;
    public const int HashSizeBytes = 32;

    public static string HashSecret(string secret, int iterations = DefaultIterations)
    {
        if (string.IsNullOrWhiteSpace(secret))
            throw new ArgumentException("Secret cannot be empty.", nameof(secret));
        if (iterations < DefaultIterations)
            throw new ArgumentOutOfRangeException(nameof(iterations), $"Iterations must be at least {DefaultIterations}.");

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(secret),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            HashSizeBytes);

        return $"PBKDF2-SHA256${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool VerifySecret(string? secret, string? encodedHash)
    {
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(encodedHash))
            return false;

        var parts = encodedHash.Split('$');
        if (parts.Length != 4 || parts[0] != "PBKDF2-SHA256")
            return false;

        if (!int.TryParse(parts[1], out int iterations) || iterations < 100_000)
            return false;

        byte[] salt;
        byte[] expectedHash;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expectedHash = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        byte[] actualHash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(secret),
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            expectedHash.Length);

        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
    }

    public static string GenerateRecoveryCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        Span<char> chars = stackalloc char[19]; // XXXX-XXXX-XXXX-XXXX
        byte[] rnd = RandomNumberGenerator.GetBytes(16);
        int idx = 0;
        for (int i = 0; i < 16; i++)
        {
            if (i > 0 && i % 4 == 0)
            {
                chars[idx++] = '-';
            }
            chars[idx++] = alphabet[rnd[i] % alphabet.Length];
        }
        return new string(chars);
    }

    /// <summary>
    /// Returns the lockout delay after consecutive failed attempts.
    /// First 4 failures have 0 delay; starting at 5 failures, delay grows exponentially (5s, 15s, 30s, 60s, max 300s).
    /// </summary>
    public static TimeSpan GetLockoutDelay(int consecutiveFailures)
    {
        if (consecutiveFailures < 5) return TimeSpan.Zero;
        return consecutiveFailures switch
        {
            5 => TimeSpan.FromSeconds(5),
            6 => TimeSpan.FromSeconds(15),
            7 => TimeSpan.FromSeconds(30),
            8 => TimeSpan.FromSeconds(60),
            _ => TimeSpan.FromSeconds(Math.Min(300, 60 * (1 << Math.Min(3, consecutiveFailures - 8))))
        };
    }
}
