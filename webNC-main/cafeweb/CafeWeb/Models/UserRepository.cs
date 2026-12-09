using CafeWeb.Data;
using CafeWeb.Security;
using CafeWeb.Services;
using Microsoft.EntityFrameworkCore;

namespace CafeWeb.Models;

public enum CredentialCheckStatus
{
    Success,
    InvalidCredentials,
    LockedOut,
    Disabled
}

public record CredentialCheckResult(CredentialCheckStatus Status, User? User, int? RemainingLockoutMinutes = null);

public class UserRepository
{
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    private const int PasswordReuseHistoryLimit = 5;

    private readonly CafeDbContext _db;

    public UserRepository(CafeDbContext db)
    {
        _db = db;
    }

    public User? GetByEmail(string email)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return _db.Users.AsNoTracking().FirstOrDefault(u => u.Email.ToLower() == normalized);
    }

    public User? GetById(Guid id) =>
        _db.Users.AsNoTracking().FirstOrDefault(u => u.Id == id);

    public List<User> GetAllUsers() =>
        _db.Users.AsNoTracking().OrderBy(u => u.Role).ThenBy(u => u.Email).ToList();

    public bool EmailExists(string email) => GetByEmail(email) is not null;

    public User Create(string fullName, string email, string password, string role = SecurityRoles.Customer)
    {
        var passwordHash = PasswordSecurityService.HashPassword(password);
        var user = new User
        {
            FullName = fullName.Trim(),
            Email = email.Trim(),
            Password = passwordHash,
            Role = SecurityRoles.Normalize(role),
            CreatedAt = DateTime.UtcNow,
            PasswordChangedAt = DateTime.UtcNow,
            IsActive = true
        };

        _db.Users.Add(user);
        _db.PasswordHistories.Add(new PasswordHistory
        {
            UserId = user.Id,
            PasswordHash = passwordHash,
            CreatedAt = DateTime.UtcNow
        });
        _db.SaveChanges();
        return user;
    }

    public CredentialCheckResult ValidateCredentialsWithLockout(string email, string password)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var user = _db.Users.FirstOrDefault(u => u.Email.ToLower() == normalized);
        if (user is null)
        {
            // Thực hiện phép băm giả để giảm thiểu Timing Attack dò email tồn tại
            PasswordSecurityService.VerifyPassword(password, PasswordSecurityService.HashPassword("Dummy#Timing2026!"));
            return new CredentialCheckResult(CredentialCheckStatus.InvalidCredentials, null);
        }

        if (!user.IsActive)
        {
            return new CredentialCheckResult(CredentialCheckStatus.Disabled, user);
        }

        if (user.LockoutEndUtc.HasValue && user.LockoutEndUtc.Value > DateTime.UtcNow)
        {
            var remaining = (int)Math.Ceiling((user.LockoutEndUtc.Value - DateTime.UtcNow).TotalMinutes);
            return new CredentialCheckResult(CredentialCheckStatus.LockedOut, user, remaining);
        }

        var passwordValid = PasswordSecurityService.VerifyPassword(password, user.Password);
        if (!passwordValid)
        {
            user.FailedLoginCount += 1;
            if (user.FailedLoginCount >= MaxFailedAttempts)
            {
                user.LockoutEndUtc = DateTime.UtcNow.Add(LockoutDuration);
                user.FailedLoginCount = 0;
                _db.SaveChanges();
                return new CredentialCheckResult(CredentialCheckStatus.LockedOut, user, (int)LockoutDuration.TotalMinutes);
            }

            _db.SaveChanges();
            return new CredentialCheckResult(CredentialCheckStatus.InvalidCredentials, user);
        }

        // Đăng nhập đúng -> reset bộ đếm lỗi
        user.FailedLoginCount = 0;
        user.LockoutEndUtc = null;
        if (!PasswordSecurityService.IsHashed(user.Password))
        {
            user.Password = PasswordSecurityService.HashPassword(password);
        }

        _db.SaveChanges();
        return new CredentialCheckResult(CredentialCheckStatus.Success, user);
    }

    public (bool Success, string? ErrorMessage) ChangePassword(Guid userId, string currentPassword, string newPassword)
    {
        var user = _db.Users.FirstOrDefault(u => u.Id == userId);
        if (user is null)
        {
            return (false, "Không tìm thấy tài khoản.");
        }

        if (!PasswordSecurityService.VerifyPassword(currentPassword, user.Password))
        {
            return (false, "Mật khẩu hiện tại không chính xác.");
        }

        var (strong, strengthError) = PasswordSecurityService.ValidateStrength(newPassword);
        if (!strong)
        {
            return (false, strengthError);
        }

        // Kiểm tra chống tái sử dụng 5 mật khẩu gần nhất
        var recentHashes = _db.PasswordHistories
            .AsNoTracking()
            .Where(h => h.UserId == userId)
            .OrderByDescending(h => h.CreatedAt)
            .Take(PasswordReuseHistoryLimit)
            .Select(h => h.PasswordHash)
            .ToList();

        recentHashes.Add(user.Password);
        if (recentHashes.Any(h => PasswordSecurityService.VerifyPassword(newPassword, h)))
        {
            return (false, $"Không được tái sử dụng {PasswordReuseHistoryLimit} mật khẩu gần nhất.");
        }

        var newHash = PasswordSecurityService.HashPassword(newPassword);
        user.Password = newHash;
        user.PasswordChangedAt = DateTime.UtcNow;

        _db.PasswordHistories.Add(new PasswordHistory
        {
            UserId = user.Id,
            PasswordHash = newHash,
            CreatedAt = DateTime.UtcNow
        });

        _db.SaveChanges();
        return (true, null);
    }

    public void EnableTwoFactor(Guid userId, string base32Secret, IEnumerable<string> plainBackupCodes)
    {
        var user = _db.Users.FirstOrDefault(u => u.Id == userId);
        if (user is null)
        {
            return;
        }

        user.TwoFactorSecret = base32Secret;
        user.IsTwoFactorEnabled = true;
        user.BackupCodesHash = string.Join(';', plainBackupCodes.Select(PasswordSecurityService.HashToken));
        _db.SaveChanges();
    }

    public void DisableTwoFactor(Guid userId)
    {
        var user = _db.Users.FirstOrDefault(u => u.Id == userId);
        if (user is null)
        {
            return;
        }

        user.IsTwoFactorEnabled = false;
        user.TwoFactorSecret = null;
        user.BackupCodesHash = null;
        _db.SaveChanges();
    }

    public bool ConsumeBackupCode(Guid userId, string rawCode)
    {
        var user = _db.Users.FirstOrDefault(u => u.Id == userId);
        if (user is null || string.IsNullOrWhiteSpace(user.BackupCodesHash))
        {
            return false;
        }

        var candidateHash = PasswordSecurityService.HashToken(rawCode);
        var hashes = user.BackupCodesHash
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .ToList();

        var removed = hashes.RemoveAll(h => string.Equals(h, candidateHash, StringComparison.OrdinalIgnoreCase)) > 0;
        if (!removed)
        {
            return false;
        }

        user.BackupCodesHash = string.Join(';', hashes);
        _db.SaveChanges();
        return true;
    }

    public bool UpdateUserRole(Guid userId, string newRole, TotpService totpService)
    {
        if (!SecurityRoles.IsValid(newRole))
        {
            return false;
        }

        var user = _db.Users.FirstOrDefault(u => u.Id == userId);
        if (user is null)
        {
            return false;
        }

        var normalizedRole = SecurityRoles.Normalize(newRole);
        user.Role = normalizedRole;

        // Tự động bật 2FA khi cấp quyền Admin
        if (normalizedRole == SecurityRoles.Admin && string.IsNullOrWhiteSpace(user.TwoFactorSecret))
        {
            user.TwoFactorSecret = totpService.GenerateSecretKey();
            user.IsTwoFactorEnabled = true;
        }

        _db.SaveChanges();
        return true;
    }

    public bool ToggleUserActive(Guid userId, out bool isNowActive)
    {
        isNowActive = false;
        var user = _db.Users.FirstOrDefault(u => u.Id == userId);
        if (user is null)
        {
            return false;
        }

        user.IsActive = !user.IsActive;
        if (user.IsActive)
        {
            user.LockoutEndUtc = null;
            user.FailedLoginCount = 0;
        }

        _db.SaveChanges();
        isNowActive = user.IsActive;
        return true;
    }
}
