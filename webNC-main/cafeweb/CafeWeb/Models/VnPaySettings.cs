namespace CafeWeb.Models;

public class VnPaySettings
{
    public string TmnCode { get; set; } = string.Empty;

    public string HashSecret { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html";

    public string Version { get; set; } = "2.1.0";

    public string Command { get; set; } = "pay";

    public string CurrCode { get; set; } = "VND";

    public string Locale { get; set; } = "vn";

    public string ReturnUrl { get; set; } = string.Empty;

    public bool UseMockWhenUnconfigured { get; set; } = true;
}
