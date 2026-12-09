using System.ComponentModel.DataAnnotations;
using CafeWeb.Security;

namespace CafeWeb.Models;

public class LoginViewModel
{
    [Required(ErrorMessage = "Vui lòng nhập email.")]
    [EmailAddress(ErrorMessage = "Email không hợp lệ.")]
    [Display(Name = "Email")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
    [DataType(DataType.Password)]
    [Display(Name = "Mật khẩu")]
    public string Password { get; set; } = string.Empty;
}

public class RegisterViewModel
{
    [Required(ErrorMessage = "Vui lòng nhập họ và tên.")]
    [StringLength(150, MinimumLength = 2, ErrorMessage = "Họ và tên phải từ 2 đến 150 ký tự.")]
    [Display(Name = "Họ và tên")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập email.")]
    [EmailAddress(ErrorMessage = "Email không hợp lệ.")]
    [StringLength(200)]
    [Display(Name = "Email")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
    [StringLength(128, MinimumLength = 13, ErrorMessage = "Mật khẩu cần dài hơn 12 ký tự (tối thiểu 13 ký tự).")]
    [StrongPassword]
    [DataType(DataType.Password)]
    [Display(Name = "Mật khẩu")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng xác nhận mật khẩu.")]
    [DataType(DataType.Password)]
    [Compare("Password", ErrorMessage = "Mật khẩu xác nhận không khớp.")]
    [Display(Name = "Xác nhận mật khẩu")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public class VerifyTwoFactorViewModel
{
    [Required(ErrorMessage = "Vui lòng nhập mã xác thực 6 chữ số hoặc mã khôi phục.")]
    [StringLength(32, MinimumLength = 6, ErrorMessage = "Mã xác thực không hợp lệ.")]
    [Display(Name = "Mã xác thực (TOTP / Backup Code)")]
    public string Code { get; set; } = string.Empty;

    public bool UseBackupCode { get; set; }
}

public class ChangePasswordViewModel
{
    [Required(ErrorMessage = "Vui lòng nhập mật khẩu hiện tại.")]
    [DataType(DataType.Password)]
    [Display(Name = "Mật khẩu hiện tại")]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập mật khẩu mới.")]
    [StringLength(128, MinimumLength = 13, ErrorMessage = "Mật khẩu mới phải dài hơn 12 ký tự.")]
    [StrongPassword]
    [DataType(DataType.Password)]
    [Display(Name = "Mật khẩu mới")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng xác nhận mật khẩu mới.")]
    [DataType(DataType.Password)]
    [Compare("NewPassword", ErrorMessage = "Mật khẩu xác nhận không khớp.")]
    [Display(Name = "Xác nhận mật khẩu mới")]
    public string ConfirmNewPassword { get; set; } = string.Empty;
}

public class TwoFactorSetupViewModel
{
    public bool IsEnabled { get; set; }

    public string SecretKey { get; set; } = string.Empty;

    public string QrCodeDataUri { get; set; } = string.Empty;

    public string? CurrentDemoCode { get; set; }

    [Display(Name = "Mã xác thực 6 chữ số")]
    public string VerificationCode { get; set; } = string.Empty;

    public List<string> GeneratedBackupCodes { get; set; } = new();
}
