using System.Net;
using System.Security.Cryptography;
using System.Text;
using CafeWeb.Models;
using Microsoft.Extensions.Options;
using QRCoder;

namespace CafeWeb.Services;

public class VnPayService
{
    private const string MockTmnCode = "CAFEMOCK";
    // Sinh khóa bí mật ngẫu nhiên theo phiên chạy khi ở chế độ Mock thay vì hardcode tĩnh trong mã nguồn
    private static readonly string EphemeralMockHashSecret =
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    private readonly VnPaySettings _settings;

    public VnPayService(IOptions<VnPaySettings> settings)
    {
        _settings = settings.Value;
    }

    public bool HasRealCredentials =>
        !string.IsNullOrWhiteSpace(_settings.TmnCode) &&
        !string.IsNullOrWhiteSpace(_settings.HashSecret);

    public bool IsMockMode => !HasRealCredentials && _settings.UseMockWhenUnconfigured;

    public bool IsConfigured => HasRealCredentials || IsMockMode;

    private string EffectiveTmnCode => HasRealCredentials ? _settings.TmnCode : MockTmnCode;

    private string EffectiveHashSecret => HasRealCredentials ? _settings.HashSecret : EphemeralMockHashSecret;

    public string CreatePaymentUrl(Order order, HttpContext httpContext, string? customTxnRef = null)
    {
        var returnUrl = !string.IsNullOrWhiteSpace(_settings.ReturnUrl)
            ? _settings.ReturnUrl
            : $"{httpContext.Request.Scheme}://{httpContext.Request.Host}/Cart/VnPayReturn";

        var vietnamNow = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7));
        var amount = decimal.ToInt64(decimal.Round(order.Total, 0, MidpointRounding.AwayFromZero)) * 100;
        var txnRef = !string.IsNullOrWhiteSpace(customTxnRef)
            ? customTxnRef
            : $"{order.OrderId}_{vietnamNow.ToUnixTimeSeconds()}";
        var orderInfo = order.OrderId > 0
            ? $"Thanh toan don hang {order.OrderId} - Coffee Nang"
            : "Thanh toan don hang khach - Coffee Nang";
        var clientIp = GetClientIpAddress(httpContext);

        var vnpParams = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["vnp_Version"] = _settings.Version,
            ["vnp_Command"] = _settings.Command,
            ["vnp_TmnCode"] = EffectiveTmnCode,
            ["vnp_Amount"] = amount.ToString(),
            ["vnp_CurrCode"] = _settings.CurrCode,
            ["vnp_TxnRef"] = txnRef,
            ["vnp_OrderInfo"] = orderInfo,
            ["vnp_OrderType"] = "other",
            ["vnp_Locale"] = _settings.Locale,
            ["vnp_ReturnUrl"] = returnUrl,
            ["vnp_IpAddr"] = clientIp,
            ["vnp_CreateDate"] = vietnamNow.ToString("yyyyMMddHHmmss"),
            ["vnp_ExpireDate"] = vietnamNow.AddMinutes(15).ToString("yyyyMMddHHmmss")
        };

        var signData = BuildQueryString(vnpParams);
        var secureHash = ComputeHmacSha512(EffectiveHashSecret, signData);

        var baseUrl = IsMockMode
            ? $"{httpContext.Request.Scheme}://{httpContext.Request.Host}/Cart/VnPayMock"
            : _settings.BaseUrl;

        return $"{baseUrl}?{signData}&vnp_SecureHash={secureHash}";
    }

    public string CreateMockReturnUrl(
        string returnUrl,
        string txnRef,
        string amount,
        string orderInfo,
        string bankCode,
        string responseCode)
    {
        var transactionStatus = responseCode == "00" ? "00" : "02";
        var transactionNo = responseCode == "00"
            ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString()[^8..]
            : "0";

        var vnpParams = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["vnp_Amount"] = amount,
            ["vnp_BankCode"] = string.IsNullOrWhiteSpace(bankCode) ? "NCB" : bankCode,
            ["vnp_CardType"] = "ATM",
            ["vnp_OrderInfo"] = orderInfo,
            ["vnp_PayDate"] = DateTime.Now.ToString("yyyyMMddHHmmss"),
            ["vnp_ResponseCode"] = responseCode,
            ["vnp_TmnCode"] = EffectiveTmnCode,
            ["vnp_TransactionNo"] = transactionNo,
            ["vnp_TransactionStatus"] = transactionStatus,
            ["vnp_TxnRef"] = txnRef
        };

        var signData = BuildQueryString(vnpParams);
        var secureHash = ComputeHmacSha512(EffectiveHashSecret, signData);
        return $"{returnUrl}?{signData}&vnp_SecureHash={secureHash}";
    }

    public string GenerateQrPngDataUri(string payload, int pixelsPerModule = 8)
    {
        using var qrGenerator = new QRCodeGenerator();
        using var qrCodeData = qrGenerator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        var pngQrCode = new PngByteQRCode(qrCodeData);
        var bytes = pngQrCode.GetGraphic(pixelsPerModule);
        return $"data:image/png;base64,{Convert.ToBase64String(bytes)}";
    }

    public bool ValidateSignature(IQueryCollection query)
    {
        if (!IsConfigured)
        {
            return false;
        }

        var receivedHash = query["vnp_SecureHash"].ToString();
        if (string.IsNullOrWhiteSpace(receivedHash))
        {
            return false;
        }

        var vnpParams = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var kvp in query)
        {
            if (!kvp.Key.StartsWith("vnp_", StringComparison.Ordinal) ||
                kvp.Key.Equals("vnp_SecureHash", StringComparison.Ordinal) ||
                kvp.Key.Equals("vnp_SecureHashType", StringComparison.Ordinal))
            {
                continue;
            }

            var value = kvp.Value.ToString();
            if (!string.IsNullOrEmpty(value))
            {
                vnpParams[kvp.Key] = value;
            }
        }

        var signData = BuildQueryString(vnpParams);
        var expectedHash = ComputeHmacSha512(EffectiveHashSecret, signData);
        var expectedBytes = Encoding.UTF8.GetBytes(expectedHash.ToLowerInvariant());
        var receivedBytes = Encoding.UTF8.GetBytes(receivedHash.ToLowerInvariant());

        return CryptographicOperations.FixedTimeEquals(expectedBytes, receivedBytes);
    }

    private static string BuildQueryString(SortedDictionary<string, string> parameters)
    {
        var queryBuilder = new StringBuilder();
        foreach (var kvp in parameters)
        {
            if (string.IsNullOrEmpty(kvp.Value))
            {
                continue;
            }

            if (queryBuilder.Length > 0)
            {
                queryBuilder.Append('&');
            }

            queryBuilder.Append(VnPayUrlEncode(kvp.Key));
            queryBuilder.Append('=');
            queryBuilder.Append(VnPayUrlEncode(kvp.Value));
        }

        return queryBuilder.ToString();
    }

    private static string VnPayUrlEncode(string value)
    {
        return Uri.EscapeDataString(value).Replace("%20", "+");
    }

    private static string ComputeHmacSha512(string key, string inputData)
    {
        var keyBytes = Encoding.UTF8.GetBytes(key);
        var inputBytes = Encoding.UTF8.GetBytes(inputData);
        using var hmac = new HMACSHA512(keyBytes);
        var hashBytes = hmac.ComputeHash(inputBytes);
        return Convert.ToHexStringLower(hashBytes);
    }

    private static string GetClientIpAddress(HttpContext httpContext)
    {
        var ip = httpContext.Connection.RemoteIpAddress;
        if (ip is null || IPAddress.IsLoopback(ip))
        {
            return "127.0.0.1";
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        return ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            ? ip.ToString()
            : "127.0.0.1";
    }
}
