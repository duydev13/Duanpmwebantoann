using System.Collections.Concurrent;
using CafeWeb.Data;
using CafeWeb.Models;
using Microsoft.EntityFrameworkCore;

namespace CafeWeb.Services;

/// <summary>
/// Quản lý danh sách IP bị chặn và tự động chặn (Auto-Ban) IP có hành vi tấn công lặp lại.
/// </summary>
public class IpBlacklistService
{
    private const int AutoBanThreshold = 5;
    private static readonly TimeSpan ViolationWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AutoBanDuration = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<string, List<DateTime>> _recentViolations = new(StringComparer.OrdinalIgnoreCase);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SecurityAuditService _auditService;

    public IpBlacklistService(IServiceScopeFactory scopeFactory, SecurityAuditService auditService)
    {
        _scopeFactory = scopeFactory;
        _auditService = auditService;
    }

    public async Task<BlockedIp?> GetActiveBlockAsync(string ipAddress)
    {
        if (string.IsNullOrWhiteSpace(ipAddress))
        {
            return null;
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();
        var now = DateTime.UtcNow;

        return await db.BlockedIps
            .AsNoTracking()
            .FirstOrDefaultAsync(b =>
                b.IpAddress == ipAddress &&
                (b.IsPermanent || b.ExpiresAtUtc == null || b.ExpiresAtUtc > now));
    }

    public async Task<bool> RecordViolationAsync(string ipAddress, string reason, HttpContext? httpContext = null)
    {
        if (string.IsNullOrWhiteSpace(ipAddress))
        {
            return false;
        }

        var now = DateTime.UtcNow;
        var list = _recentViolations.GetOrAdd(ipAddress, _ => new List<DateTime>());

        int count;
        lock (list)
        {
            list.RemoveAll(ts => now - ts > ViolationWindow);
            list.Add(now);
            count = list.Count;
        }

        if (count < AutoBanThreshold)
        {
            return false;
        }

        await BlockIpAsync(
            ipAddress,
            $"Tự động chặn do vi phạm WAF {count} lần trong 5 phút ({reason})",
            AutoBanDuration,
            isPermanent: false,
            blockedBy: "WAF-AutoBan",
            violationCount: count,
            httpContext: httpContext);

        lock (list)
        {
            list.Clear();
        }

        return true;
    }

    public async Task BlockIpAsync(
        string ipAddress,
        string reason,
        TimeSpan? duration,
        bool isPermanent,
        string blockedBy,
        int violationCount = 1,
        HttpContext? httpContext = null)
    {
        var normalized = ipAddress.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return;
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();

        var existing = await db.BlockedIps.FirstOrDefaultAsync(b => b.IpAddress == normalized);
        var now = DateTime.UtcNow;
        var expiresAt = isPermanent ? (DateTime?)null : now.Add(duration ?? AutoBanDuration);

        if (existing is null)
        {
            db.BlockedIps.Add(new BlockedIp
            {
                IpAddress = normalized,
                Reason = reason,
                BlockedAtUtc = now,
                ExpiresAtUtc = expiresAt,
                ViolationCount = violationCount,
                IsPermanent = isPermanent,
                BlockedBy = blockedBy
            });
        }
        else
        {
            existing.Reason = reason;
            existing.BlockedAtUtc = now;
            existing.ExpiresAtUtc = expiresAt;
            existing.ViolationCount += violationCount;
            existing.IsPermanent = isPermanent;
            existing.BlockedBy = blockedBy;
        }

        await db.SaveChangesAsync();

        await _auditService.LogAsync(
            httpContext,
            "IP_BLOCKED",
            "Critical",
            $"Đã chặn IP {normalized} ({(isPermanent ? "vĩnh viễn" : $"đến {expiresAt:dd/MM/yyyy HH:mm} UTC")}). Lý do: {reason}");
    }

    public async Task<bool> UnblockIpAsync(int id, HttpContext? httpContext = null)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();

        var record = await db.BlockedIps.FirstOrDefaultAsync(b => b.Id == id);
        if (record is null)
        {
            return false;
        }

        var ip = record.IpAddress;
        db.BlockedIps.Remove(record);
        await db.SaveChangesAsync();

        await _auditService.LogAsync(
            httpContext,
            "IP_UNBLOCKED",
            "Warning",
            $"Quản trị viên đã gỡ chặn IP {ip}.");

        return true;
    }

    public async Task<List<BlockedIp>> GetAllBlockedIpsAsync()
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();
        return await db.BlockedIps
            .AsNoTracking()
            .OrderByDescending(b => b.BlockedAtUtc)
            .ToListAsync();
    }
}
