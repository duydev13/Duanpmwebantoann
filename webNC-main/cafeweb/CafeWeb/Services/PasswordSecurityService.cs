using System.Security.Cryptography;
using System.Text;

namespace CafeWeb.Services;

/// <summary>
/// Dịch vụ băm và kiểm tra mật khẩu an toàn sử dụng PBKDF2-HMAC-SHA512 (chuẩn OWASP 2024+: 600.000 vòng lặp, salt 128-bit).
/// </summary>
public static class PasswordSecurityService
{
    public const int MinimumPasswordLength = 13; // Yêu cầu > 12 ký tự
    private const string Prefix = "PBKDF2-SHA512";
    private const int Iterations = 600_000;
    private const int SaltSize = 16; // 128-bit
    private const int HashSize = 32; // 256-bit

    private static readonly HashSet<string> CommonWeakPasswords = new(StringComparer.OrdinalIgnoreCase)
    {
        "123456", "admin123", "password", "password123", "qwerty123", "1234567890123",
        "admin@1234567", "P@ssw0rd12345"
    };

    public static bool IsHashed(string? storedPassword) =>
        !string.IsNullOrWhiteSpace(storedPassword) &&
        storedPassword.StartsWith(Prefix + "$", StringComparison.Ordinal);

    public static string HashPassword(string plainPassword)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plainPassword);

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(plainPassword),
            salt,
            Iterations,
            HashAlgorithmName.SHA512,
            HashSize);

        return $"{Prefix}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool VerifyPassword(string plainPassword, string storedHash)
    {
        if (string.IsNullOrEmpty(plainPassword) || string.IsNullOrWhiteSpace(storedHash))
        {
            return false;
        }

        if (!IsHashed(storedHash))
        {
            // Fallback an toàn chống Timing Attack cho dữ liệu cũ chưa kịp migrate (nếu có)
            var a = SHA256.HashData(Encoding.UTF8.GetBytes(plainPassword));
            var b = SHA256.HashData(Encoding.UTF8.GetBytes(storedHash));
            return CryptographicOperations.FixedTimeEquals(a, b);
        }

        var parts = storedHash.Split('$');
        if (parts.Length != 4 || !int.TryParse(parts[1], out var iterations))
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expectedHash = Convert.FromBase64String(parts[3]);
            var actualHash = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(plainPassword),
                salt,
                iterations,
                HashAlgorithmName.SHA512,
                expectedHash.Length);

            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static (bool IsValid, string? ErrorMessage) ValidateStrength(string password, int minLength = MinimumPasswordLength)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            return (false, "Mật khẩu không được để trống.");
        }

        if (password.Length < minLength)
        {
            return (false, $"Mật khẩu phải có độ dài tối thiểu {minLength} ký tự (> 12 ký tự).");
        }

        if (password.Any(char.IsWhiteSpace))
        {
            return (false, "Mật khẩu không được chứa khoảng trắng.");
        }

        var hasUpper = password.Any(char.IsUpper);
        var hasLower = password.Any(char.IsLower);
        var hasDigit = password.Any(char.IsDigit);
        var hasSpecial = password.Any(c => !char.IsLetterOrDigit(c));

        if (!hasUpper || !hasLower || !hasDigit || !hasSpecial)
        {
            return (false, "Mật khẩu phải bao gồm chữ hoa, chữ thường, chữ số và ký tự đặc biệt.");
        }

        if (CommonWeakPasswords.Contains(password))
        {
            return (false, "Mật khẩu này quá phổ biến, vui lòng chọn mật khẩu mạnh và duy nhất.");
        }

        return (true, null);
    }

    public static string HashToken(string token)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim().ToUpperInvariant()));
        return Convert.ToHexStringLower(hash);
    }
}
