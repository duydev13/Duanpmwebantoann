using CafeWeb.Models;
using CafeWeb.Security;
using CafeWeb.Services;
using Microsoft.EntityFrameworkCore;

namespace CafeWeb.Data;

public static class DbInitializer
{
    // Mật khẩu khởi tạo mạnh (> 12 ký tự, chữ hoa, chữ thường, số, ký tự đặc biệt) cho môi trường demo học thuật
    public const string DefaultAdminPassword = "Admin@CafeNang2026!";
    public const string DefaultStaffPassword = "Staff@CafeNang2026!";
    public const string DefaultCustomerPassword = "Customer@Nang2026!";

    public static void Initialize(CafeDbContext context, TotpService totpService)
    {
        context.Database.EnsureCreated();

        EnsureColumnExists(context, "Orders", "UserEmail", "TEXT NULL");
        EnsureColumnExists(context, "Users", "Role", "TEXT NOT NULL DEFAULT 'Customer'");
        EnsureColumnExists(context, "Users", "PasswordChangedAt", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00Z'");
        EnsureColumnExists(context, "Users", "FailedLoginCount", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumnExists(context, "Users", "LockoutEndUtc", "TEXT NULL");
        EnsureColumnExists(context, "Users", "IsTwoFactorEnabled", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumnExists(context, "Users", "TwoFactorSecret", "TEXT NULL");
        EnsureColumnExists(context, "Users", "BackupCodesHash", "TEXT NULL");
        EnsureColumnExists(context, "Users", "IsActive", "INTEGER NOT NULL DEFAULT 1");

        EnsureAuxiliaryTables(context);

        // Nâng cấp tự động tất cả mật khẩu plaintext cũ sang PBKDF2-HMAC-SHA512
        var existingUsers = context.Users.ToList();
        foreach (var existing in existingUsers)
        {
            if (!PasswordSecurityService.IsHashed(existing.Password))
            {
                var replacementPlain = existing.Email.ToLowerInvariant() switch
                {
                    "admin@cafenang.vn" => DefaultAdminPassword,
                    "staff@cafenang.vn" => DefaultStaffPassword,
                    "demo@cafenang.vn" => DefaultCustomerPassword,
                    _ => existing.Password
                };

                existing.Password = PasswordSecurityService.HashPassword(replacementPlain);
                existing.PasswordChangedAt = DateTime.UtcNow;
                existing.IsActive = true;
            }

            if (string.Equals(existing.Role, SecurityRoles.Admin, StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(existing.TwoFactorSecret))
            {
                existing.TwoFactorSecret = totpService.GenerateSecretKey();
                existing.IsTwoFactorEnabled = true;
            }
        }

        EnsureSeedUser(
            context,
            "Coffee Lover",
            "demo@cafenang.vn",
            DefaultCustomerPassword,
            SecurityRoles.Customer,
            enableTwoFactor: false,
            totpService);

        EnsureSeedUser(
            context,
            "Barista Cà Phê Nắng",
            "staff@cafenang.vn",
            DefaultStaffPassword,
            SecurityRoles.Staff,
            enableTwoFactor: false,
            totpService);

        EnsureSeedUser(
            context,
            "Admin Cà Phê Nắng",
            "admin@cafenang.vn",
            DefaultAdminPassword,
            SecurityRoles.Admin,
            enableTwoFactor: true,
            totpService);

        if (!context.Products.Any())
        {
            context.Products.AddRange(ProductRepository.SeedProducts);
        }

        context.SaveChanges();
    }

    private static void EnsureSeedUser(
        CafeDbContext context,
        string fullName,
        string email,
        string plainPassword,
        string role,
        bool enableTwoFactor,
        TotpService totpService)
    {
        var normalized = email.ToLowerInvariant();
        if (context.Users.Any(u => u.Email.ToLower() == normalized))
        {
            return;
        }

        var passwordHash = PasswordSecurityService.HashPassword(plainPassword);
        var user = new User
        {
            FullName = fullName,
            Email = email,
            Password = passwordHash,
            Role = role,
            CreatedAt = DateTime.UtcNow,
            PasswordChangedAt = DateTime.UtcNow,
            IsTwoFactorEnabled = enableTwoFactor,
            TwoFactorSecret = enableTwoFactor ? totpService.GenerateSecretKey() : null,
            IsActive = true
        };

        context.Users.Add(user);
        context.PasswordHistories.Add(new PasswordHistory
        {
            UserId = user.Id,
            PasswordHash = passwordHash,
            CreatedAt = DateTime.UtcNow
        });
    }

    private static void EnsureColumnExists(CafeDbContext context, string tableName, string columnName, string columnDefinition)
    {
        var connection = context.Database.GetDbConnection();
        var shouldClose = connection.State != System.Data.ConnectionState.Open;
        if (shouldClose)
        {
            connection.Open();
        }

        try
        {
            using var checkCmd = connection.CreateCommand();
            checkCmd.CommandText = $"PRAGMA table_info(\"{tableName}\");";
            using var reader = checkCmd.ExecuteReader();
            var exists = false;
            while (reader.Read())
            {
                if (string.Equals(reader["name"]?.ToString(), columnName, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }

            if (!exists)
            {
                using var alterCmd = connection.CreateCommand();
                alterCmd.CommandText = $"ALTER TABLE \"{tableName}\" ADD COLUMN \"{columnName}\" {columnDefinition};";
                alterCmd.ExecuteNonQuery();
            }
        }
        finally
        {
            if (shouldClose)
            {
                connection.Close();
            }
        }
    }

    private static void EnsureAuxiliaryTables(CafeDbContext context)
    {
        context.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS "ChatMessages" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_ChatMessages" PRIMARY KEY AUTOINCREMENT,
                "SenderName" TEXT NOT NULL,
                "SenderRole" TEXT NOT NULL,
                "Message" TEXT NOT NULL,
                "SentAt" TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS "PasswordHistories" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_PasswordHistories" PRIMARY KEY AUTOINCREMENT,
                "UserId" TEXT NOT NULL,
                "PasswordHash" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS "SecurityAuditLogs" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_SecurityAuditLogs" PRIMARY KEY AUTOINCREMENT,
                "TimestampUtc" TEXT NOT NULL,
                "EventType" TEXT NOT NULL,
                "Severity" TEXT NOT NULL,
                "UserEmail" TEXT NOT NULL,
                "UserRole" TEXT NOT NULL,
                "IpAddress" TEXT NOT NULL,
                "UserAgent" TEXT NOT NULL,
                "RequestPath" TEXT NOT NULL,
                "HttpMethod" TEXT NOT NULL,
                "Details" TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS "BlockedIps" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_BlockedIps" PRIMARY KEY AUTOINCREMENT,
                "IpAddress" TEXT NOT NULL UNIQUE,
                "Reason" TEXT NOT NULL,
                "BlockedAtUtc" TEXT NOT NULL,
                "ExpiresAtUtc" TEXT NULL,
                "ViolationCount" INTEGER NOT NULL DEFAULT 1,
                "IsPermanent" INTEGER NOT NULL DEFAULT 0,
                "BlockedBy" TEXT NOT NULL DEFAULT 'WAF-AutoBan'
            );
            """);
    }
}
