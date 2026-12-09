using System.Security.Cryptography;
using System.Text;
using QRCoder;

namespace CafeWeb.Services;

/// <summary>
/// Cài đặt chuẩn xác thực đa nhân tố TOTP (RFC 6238, HMAC-SHA1, 6 chữ số, chu kỳ 30 giây).
/// Tương thích hoàn toàn với Google Authenticator, Microsoft Authenticator và Authy.
/// </summary>
public class TotpService
{
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int StepSeconds = 30;
    private const int CodeDigits = 6;

    public string GenerateSecretKey(int byteLength = 20)
    {
        var bytes = RandomNumberGenerator.GetBytes(byteLength);
        return ToBase32(bytes);
    }

    public string BuildOtpAuthUri(string issuer, string accountEmail, string base32Secret)
    {
        var encodedIssuer = Uri.EscapeDataString(issuer);
        var encodedAccount = Uri.EscapeDataString(accountEmail);
        return $"otpauth://totp/{encodedIssuer}:{encodedAccount}?secret={base32Secret}&issuer={encodedIssuer}&algorithm=SHA1&digits={CodeDigits}&period={StepSeconds}";
    }

    public string GenerateQrCodeDataUri(string otpAuthUri)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(otpAuthUri, QRCodeGenerator.ECCLevel.M);
        var qrCode = new PngByteQRCode(data);
        var bytes = qrCode.GetGraphic(6);
        return $"data:image/png;base64,{Convert.ToBase64String(bytes)}";
    }

    public string ComputeCode(string base32Secret, DateTimeOffset? timestamp = null)
    {
        var secretBytes = FromBase32(base32Secret);
        var unixTime = (timestamp ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var counter = unixTime / StepSeconds;
        return ComputeHotp(secretBytes, counter);
    }

    public bool VerifyCode(string? base32Secret, string? userCode, int allowedDriftSteps = 1)
    {
        if (string.IsNullOrWhiteSpace(base32Secret) || string.IsNullOrWhiteSpace(userCode))
        {
            return false;
        }

        var normalizedCode = userCode.Replace(" ", string.Empty).Replace("-", string.Empty).Trim();
        if (normalizedCode.Length != CodeDigits || !normalizedCode.All(char.IsDigit))
        {
            return false;
        }

        byte[] secretBytes;
        try
        {
            secretBytes = FromBase32(base32Secret);
        }
        catch
        {
            return false;
        }

        var currentCounter = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / StepSeconds;
        var inputBytes = Encoding.UTF8.GetBytes(normalizedCode);

        for (var offset = -allowedDriftSteps; offset <= allowedDriftSteps; offset++)
        {
            var expected = ComputeHotp(secretBytes, currentCounter + offset);
            var expectedBytes = Encoding.UTF8.GetBytes(expected);
            if (CryptographicOperations.FixedTimeEquals(inputBytes, expectedBytes))
            {
                return true;
            }
        }

        return false;
    }

    public List<string> GenerateBackupCodes(int count = 6)
    {
        var codes = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var raw = RandomNumberGenerator.GetBytes(4);
            var hex = Convert.ToHexString(raw);
            codes.Add($"{hex[..4]}-{hex[4..]}");
        }

        return codes;
    }

    private static string ComputeHotp(byte[] secretKey, long counter)
    {
        var counterBytes = BitConverter.GetBytes(counter);
        if (BitConverter.IsLittleEndian)
        {
            Array.Reverse(counterBytes);
        }

        using var hmac = new HMACSHA1(secretKey);
        var hash = hmac.ComputeHash(counterBytes);

        var offset = hash[^1] & 0x0F;
        var binaryCode =
            ((hash[offset] & 0x7F) << 24) |
            ((hash[offset + 1] & 0xFF) << 16) |
            ((hash[offset + 2] & 0xFF) << 8) |
            (hash[offset + 3] & 0xFF);

        var otp = binaryCode % (int)Math.Pow(10, CodeDigits);
        return otp.ToString(new string('0', CodeDigits));
    }

    private static string ToBase32(byte[] data)
    {
        var result = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = data[0];
        var next = 1;
        var bitsLeft = 8;

        while (bitsLeft > 0 || next < data.Length)
        {
            if (bitsLeft < 5)
            {
                if (next < data.Length)
                {
                    buffer <<= 8;
                    buffer |= data[next++] & 0xFF;
                    bitsLeft += 8;
                }
                else
                {
                    var pad = 5 - bitsLeft;
                    buffer <<= pad;
                    bitsLeft += pad;
                }
            }

            var index = 0x1F & (buffer >> (bitsLeft - 5));
            bitsLeft -= 5;
            result.Append(Base32Alphabet[index]);
        }

        return result.ToString();
    }

    private static byte[] FromBase32(string base32)
    {
        var cleaned = base32.Trim().Replace("=", string.Empty).Replace(" ", string.Empty).ToUpperInvariant();
        var output = new List<byte>(cleaned.Length * 5 / 8);
        var buffer = 0;
        var bitsLeft = 0;

        foreach (var ch in cleaned)
        {
            var val = Base32Alphabet.IndexOf(ch);
            if (val < 0)
            {
                throw new FormatException("Invalid Base32 character.");
            }

            buffer = (buffer << 5) | val;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                output.Add((byte)((buffer >> (bitsLeft - 8)) & 0xFF));
                bitsLeft -= 8;
            }
        }

        return output.ToArray();
    }
}
