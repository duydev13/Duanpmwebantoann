using System.ComponentModel.DataAnnotations;

namespace CafeWeb.Models;

public class ProductViewModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập tên sản phẩm.")]
    [StringLength(150, MinimumLength = 2, ErrorMessage = "Tên sản phẩm phải từ 2 đến 150 ký tự.")]
    [Display(Name = "Tên sản phẩm")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mô tả sản phẩm.")]
    [StringLength(500, ErrorMessage = "Mô tả tối đa 500 ký tự.")]
    [Display(Name = "Mô tả")]
    public string Description { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập giá bán.")]
    [Range(1000, 10000000, ErrorMessage = "Giá bán phải từ 1.000 ₫ đến 10.000.000 ₫.")]
    [Display(Name = "Giá bán (VNĐ)")]
    public decimal Price { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập đường dẫn ảnh (HTTPS hoặc nội bộ).")]
    [StringLength(500)]
    [Display(Name = "Đường dẫn ảnh (HTTPS)")]
    public string ImageUrl { get; set; } = string.Empty;

    public static bool IsSafeImageUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        var trimmed = url.Trim();
        if (trimmed.StartsWith("/", StringComparison.Ordinal) && !trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
               string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }
}
