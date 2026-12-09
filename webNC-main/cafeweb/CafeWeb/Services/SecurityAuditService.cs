using System.Security.Claims;
using System.Text.Json;
using CafeWeb.Data;
using CafeWeb.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace CafeWeb.Services;

/// <summary>
/// Dịch vụ ghi nhận nhật ký bảo mật (Audit Logging) song song vào SQLite và file JSON Lines (chuẩn tích hợp SIEM).
/// </summary>
public class SecurityAuditService
{
    private static readonly SemaphoreSlim FileLock = new(1, 1);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly string _logDirectory;
    private readonly ILogger<SecurityAuditService> _logger;

    public SecurityAuditService(
        IServiceScopeFactory scopeFactory,
        IWebHostEnvironment env,
        ILogger<SecurityAuditService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _logDirectory = Path.Combine(env.ContentRootPath, "logs");
        Directory.CreateDirectory(_logDirectory);
    }

    public async Task LogAsync(
        HttpContext? httpContext,
        string eventType,
        string severity,
        string details,
        string? userEmailOverride = null,
        string? userRoleOverride = null)
    {
        var session = httpContext?.Features.Get<ISessionFeature>()?.Session;

        var email = userEmailOverride
            ?? httpContext?.User?.FindFirstValue(ClaimTypes.Email)
            ?? session?.GetString("Auth.UserEmail")
            ?? "Anonymous";

        var role = userRoleOverride
            ?? httpContext?.User?.FindFirstValue(ClaimTypes.Role)
            ?? session?.GetString("Auth.UserRole")
            ?? "Guest";

        var ip = GetClientIp(httpContext);
        var userAgent = httpContext?.Request.Headers.UserAgent.ToString() ?? "Unknown";
        if (userAgent.Length > 300)
        {
            userAgent = userAgent[..300];
        }

        var entry = new SecurityAuditLog
        {
            TimestampUtc = DateTime.UtcNow,
            EventType = eventType,
            Severity = severity,
            UserEmail = email,
            UserRole = role,
            IpAddress = ip,
            UserAgent = userAgent,
            RequestPath = httpContext?.Request.Path.ToString() ?? string.Empty,
            HttpMethod = httpContext?.Request.Method ?? string.Empty,
            Details = details.Length > 1000 ? details[..1000] : details
        };

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();
            db.SecurityAuditLogs.Add(entry);
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Không thể ghi SecurityAuditLog vào database.");
        }

        await AppendToJsonLinesFileAsync(entry);
    }

    public async Task<List<SecurityAuditLog>> GetRecentLogsAsync(int take = 150, string? severity = null, string? eventType = null)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();

        var query = db.SecurityAuditLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(severity))
        {
            query = query.Where(x => x.Severity == severity);
        }

        if (!string.IsNullOrWhiteSpace(eventType))
        {
            query = query.Where(x => x.EventType == eventType);
        }

        return await query
            .OrderByDescending(x => x.Id)
            .Take(take)
            .ToListAsync();
    }

    public static string GetClientIp(HttpContext? context)
    {
        if (context is null)
        {
            return "127.0.0.1";
        }

        var ip = context.Connection.RemoteIpAddress;
        if (ip is null)
        {
            return "127.0.0.1";
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        return ip.ToString();
    }

    private async Task AppendToJsonLinesFileAsync(SecurityAuditLog entry)
    {
        var filePath = Path.Combine(_logDirectory, $"security-{DateTime.UtcNow:yyyyMMdd}.jsonl");
        var line = JsonSerializer.Serialize(new
        {
            timestamp = entry.TimestampUtc.ToString("O"),
            eventType = entry.EventType,
            severity = entry.Severity,
            userEmail = entry.UserEmail,
            userRole = entry.UserRole,
            ipAddress = entry.IpAddress,
            method = entry.HttpMethod,
            path = entry.RequestPath,
            userAgent = entry.UserAgent,
            details = entry.Details
        });

        await FileLock.WaitAsync();
        try
        {
            await File.AppendAllTextAsync(filePath, line + Environment.NewLine);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể ghi file nhật ký bảo mật JSONL.");
        }
        finally
        {
            FileLock.Release();
        }
    }
}
