using System;
using CafeWeb.Security;

namespace CafeWeb.Models;

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string FullName { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    /// <summary>
    /// Lưu chuỗi băm PBKDF2-HMAC-SHA512 (không bao giờ lưu mật khẩu dạng văn bản thuần).
    /// </summary>
    public string Password { get; set; } = string.Empty;

    public string Role { get; set; } = SecurityRoles.Customer;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime PasswordChangedAt { get; set; } = DateTime.UtcNow;

    public int FailedLoginCount { get; set; }

    public DateTime? LockoutEndUtc { get; set; }

    public bool IsTwoFactorEnabled { get; set; }

    public string? TwoFactorSecret { get; set; }

    public string? BackupCodesHash { get; set; }

    public bool IsActive { get; set; } = true;

    public bool IsLockedOut => LockoutEndUtc.HasValue && LockoutEndUtc.Value > DateTime.UtcNow;

    public bool IsPasswordExpired => (DateTime.UtcNow - PasswordChangedAt).TotalDays >= 90;
}
