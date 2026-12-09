using System.ComponentModel.DataAnnotations;

namespace CafeWeb.Models;

public class CheckoutModel
{
    [Required(ErrorMessage = "Tên khách hàng là bắt buộc")]
    public string CustomerName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Số điện thoại là bắt buộc")]
    [Phone(ErrorMessage = "Số điện thoại không hợp lệ")]
    public string Phone { get; set; } = string.Empty;

    [Required(ErrorMessage = "Địa chỉ là bắt buộc")]
    public string Address { get; set; } = string.Empty;

    [Required(ErrorMessage = "Phương thức thanh toán là bắt buộc")]
    public string PaymentMethod { get; set; } = string.Empty;
}
