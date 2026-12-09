namespace CafeWeb.Models;

public class Order
{
    public int OrderId { get; set; }

    public string? UserEmail { get; set; }

    public string CustomerName { get; set; } = string.Empty;

    public string Phone { get; set; } = string.Empty;

    public string Address { get; set; } = string.Empty;

    public string PaymentMethod { get; set; } = string.Empty;

    public List<OrderItem> Items { get; set; } = new();

    public decimal Total => Items.Sum(i => i.Total);

    public DateTime CreatedAt { get; set; }

    public string Status { get; set; } = "Đang xử lý";

    public string VnPayTransactionNo { get; set; } = string.Empty;

    public string VnPayResponseCode { get; set; } = string.Empty;

    public DateTime? PaidAt { get; set; }

    public bool IsVnPay =>
        PaymentMethod.Equals("VNPay", StringComparison.OrdinalIgnoreCase);

    public bool IsSavedToHistory =>
        OrderId > 0 && !string.IsNullOrWhiteSpace(UserEmail);
}
