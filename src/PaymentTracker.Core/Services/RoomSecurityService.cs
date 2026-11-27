using System.Security.Cryptography;
using System.Text;

namespace PaymentTracker.Core.Services;

public static class RoomSecurityService
{
    public const int Pbkdf2Iterations = 65536;
    public const int Pbkdf2KeyBytes = 32; // 256-bit
    public const int SaltBytesLength = 16;
    private const string RoomKeyAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string GenerateRoomKey()
    {
        Span<char> buffer = stackalloc char[10];
        "KEY-".AsSpan().CopyTo(buffer);
        for (var i = 4; i < 10; i++)
        {
            buffer[i] = RoomKeyAlphabet[RandomNumberGenerator.GetInt32(RoomKeyAlphabet.Length)];
        }
        return new string(buffer);
    }

    public static string GenerateSigningSecretHex()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string GenerateSaltBase64()
    {
        Span<byte> salt = stackalloc byte[SaltBytesLength];
        RandomNumberGenerator.Fill(salt);
        return Convert.ToBase64String(salt);
    }

    /// <summary>
    /// Hashes password using PBKDF2-HMAC-SHA256 (65,536 iterations, 256-bit key),
    /// producing the exact same lowercase hex output as Java SecretKeyFactory("PBKDF2WithHmacSHA256").
    /// </summary>
    public static string HashPasswordPbkdf2(string password, string? saltBase64)
    {
        var safePassword = password ?? string.Empty;
        if (string.IsNullOrWhiteSpace(saltBase64))
        {
            return Sha256Hex(safePassword);
        }

        var saltBytes = Convert.FromBase64String(saltBase64.Trim());
        var passwordBytes = Encoding.UTF8.GetBytes(safePassword);
        var derived = Rfc2898DeriveBytes.Pbkdf2(
            passwordBytes,
            saltBytes,
            Pbkdf2Iterations,
            HashAlgorithmName.SHA256,
            Pbkdf2KeyBytes);

        return Convert.ToHexString(derived).ToLowerInvariant();
    }

    public static bool VerifyPassword(string? inputPassword, string? storedHashHex, string? storedSaltBase64)
    {
        if (inputPassword is null || string.IsNullOrWhiteSpace(storedHashHex))
        {
            return false;
        }

        var expected = Encoding.UTF8.GetBytes(storedHashHex.Trim().ToLowerInvariant());

        if (!string.IsNullOrWhiteSpace(storedSaltBase64))
        {
            var pbkdf2 = Encoding.UTF8.GetBytes(HashPasswordPbkdf2(inputPassword, storedSaltBase64));
            if (pbkdf2.Length == expected.Length && CryptographicOperations.FixedTimeEquals(pbkdf2, expected))
            {
                return true;
            }
        }

        var sha256 = Encoding.UTF8.GetBytes(Sha256Hex(inputPassword));
        return sha256.Length == expected.Length && CryptographicOperations.FixedTimeEquals(sha256, expected);
    }

    public static string Sha256Hex(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input ?? string.Empty));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string? ValidatePasswordStrength(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 8)
        {
            return "Password must be at least 8 characters long.";
        }
        if (!password.Any(char.IsUpper))
        {
            return "Password must include at least 1 uppercase letter (A-Z).";
        }
        if (!password.Any(char.IsLower))
        {
            return "Password must include at least 1 lowercase letter (a-z).";
        }
        if (!password.Any(char.IsDigit))
        {
            return "Password must include at least 1 number (0-9).";
        }
        return null;
    }

    public static (int Score, string Label) GetPasswordStrength(string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return (0, "Weak");
        }

        var score = 0;
        if (password.Length >= 8) score++;
        if (password.Length >= 12) score++;
        if (password.Any(char.IsUpper) && password.Any(char.IsLower)) score++;
        if (password.Any(char.IsDigit)) score++;
        if (password.Any(c => !char.IsLetterOrDigit(c))) score++;

        if (password.Length < 8)
        {
            return (1, "Weak");
        }

        return score switch
        {
            >= 4 => (4, "Strong"),
            3 => (3, "Fair"),
            _ => (2, "Weak")
        };
    }
}
