using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.RegularExpressions;
using CafeWeb.Data;
using CafeWeb.Models;
using CafeWeb.Security;
using CafeWeb.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace CafeWeb.Hubs;

public class CafeRealtimeHub : Hub
{
    public const string BaristaGroup = "barista";
    private const int MaxMessagesPerWindow = 5;
    private static readonly TimeSpan ChatRateWindow = TimeSpan.FromSeconds(10);

    private static readonly ConcurrentDictionary<string, byte> OnlineConnections = new();
    private static readonly ConcurrentDictionary<string, Queue<DateTime>> ChatRateLimits = new();

    private static readonly Regex UnsafeMarkupPattern = new(
        @"(?i)(<\s*script|javascript\s*:|on\w+\s*=|<\s*iframe|<\s*svg)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly CafeDbContext _db;
    private readonly SecurityAuditService _auditService;

    public CafeRealtimeHub(CafeDbContext db, SecurityAuditService auditService)
    {
        _db = db;
        _auditService = auditService;
    }

    public static string UserGroup(string email) => $"user:{email.Trim().ToLowerInvariant()}";

    public static string OrderGroup(int orderId) => $"order:{orderId}";

    public override async Task OnConnectedAsync()
    {
        OnlineConnections.TryAdd(Context.ConnectionId, 0);

        var userEmail = GetCurrentUserEmail();
        if (!string.IsNullOrWhiteSpace(userEmail))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userEmail));
        }

        await Clients.All.SendAsync("OnlineCountChanged", OnlineConnections.Count);

        var recentMessages = await _db.ChatMessages
            .AsNoTracking()
            .OrderByDescending(m => m.Id)
            .Take(25)
            .OrderBy(m => m.Id)
            .Select(m => new
            {
                id = m.Id,
                senderName = m.SenderName,
                senderRole = m.SenderRole,
                message = m.Message,
                sentAt = m.SentAt.ToString("HH:mm")
            })
            .ToListAsync();

        await Clients.Caller.SendAsync("ChatHistory", recentMessages);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        OnlineConnections.TryRemove(Context.ConnectionId, out _);
        ChatRateLimits.TryRemove(Context.ConnectionId, out _);
        await Clients.All.SendAsync("OnlineCountChanged", OnlineConnections.Count);
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>
    /// Kiểm tra quyền sở hữu đơn hàng trước khi tham gia phòng realtime (chống IDOR).
    /// </summary>
    public async Task JoinOrderRoom(int orderId)
    {
        var role = GetCurrentUserRole();
        var isPrivileged = string.Equals(role, SecurityRoles.Admin, StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(role, SecurityRoles.Staff, StringComparison.OrdinalIgnoreCase);

        if (!isPrivileged)
        {
            var email = GetCurrentUserEmail();
            if (string.IsNullOrWhiteSpace(email))
            {
                await _auditService.LogAsync(Context.GetHttpContext(), "SIGNALR_IDOR_BLOCKED", "Warning",
                    $"Khách chưa đăng nhập cố tham gia phòng theo dõi đơn hàng #{orderId}.");
                return;
            }

            var normalized = email.Trim().ToLowerInvariant();
            var ownsOrder = await _db.Orders.AsNoTracking().AnyAsync(o =>
                o.OrderId == orderId &&
                o.UserEmail != null &&
                o.UserEmail.ToLower() == normalized);

            if (!ownsOrder)
            {
                await _auditService.LogAsync(Context.GetHttpContext(), "SIGNALR_IDOR_BLOCKED", "Warning",
                    $"Người dùng {email} cố tham gia phòng theo dõi đơn hàng #{orderId} không thuộc sở hữu.");
                return;
            }
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, OrderGroup(orderId));
    }

    /// <summary>
    /// Chỉ Staff (Barista) và Admin được phép tham gia Bảng pha chế Realtime.
    /// </summary>
    public async Task JoinBaristaRoom()
    {
        var role = GetCurrentUserRole();
        var allowed = string.Equals(role, SecurityRoles.Admin, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(role, SecurityRoles.Staff, StringComparison.OrdinalIgnoreCase);

        if (!allowed)
        {
            await _auditService.LogAsync(Context.GetHttpContext(), "SIGNALR_BARISTA_DENIED", "Warning",
                $"Từ chối tham gia BaristaGroup từ tài khoản vai trò {role ?? "Guest"}.");
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, BaristaGroup);
    }

    public async Task SendChatMessage(string? senderName, string? senderRole, string message)
    {
        // Chống spam/flood chat (tối đa 5 tin nhắn / 10 giây / kết nối)
        if (!CheckChatRateLimit(Context.ConnectionId))
        {
            await _auditService.LogAsync(Context.GetHttpContext(), "CHAT_RATE_LIMITED", "Warning",
                "Kết nối SignalR vượt quá tần suất gửi tin nhắn cho phép.");
            return;
        }

        var trimmedMessage = (message ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedMessage))
        {
            return;
        }

        if (UnsafeMarkupPattern.IsMatch(trimmedMessage))
        {
            await _auditService.LogAsync(Context.GetHttpContext(), "CHAT_XSS_BLOCKED", "Critical",
                "Chặn tin nhắn chat chứa mã kịch bản độc hại (XSS).");
            return;
        }

        if (trimmedMessage.Length > 500)
        {
            trimmedMessage = trimmedMessage[..500];
        }

        var userRole = GetCurrentUserRole();
        var userName = GetCurrentUserName();

        var resolvedRole = userRole switch
        {
            SecurityRoles.Admin => "Quản trị viên (Admin)",
            SecurityRoles.Staff => "Nhân viên quán (Barista)",
            _ => "Khách hàng"
        };

        var resolvedName = !string.IsNullOrWhiteSpace(userName)
            ? userName
            : "Khách ghé quán";

        if (resolvedName.Length > 80)
        {
            resolvedName = resolvedName[..80];
        }

        var chatEntity = new ChatMessage
        {
            SenderName = resolvedName,
            SenderRole = resolvedRole,
            Message = trimmedMessage,
            SentAt = DateTime.Now
        };

        _db.ChatMessages.Add(chatEntity);
        await _db.SaveChangesAsync();

        await Clients.All.SendAsync("ReceiveChatMessage", new
        {
            id = chatEntity.Id,
            senderName = chatEntity.SenderName,
            senderRole = chatEntity.SenderRole,
            message = chatEntity.Message,
            sentAt = chatEntity.SentAt.ToString("HH:mm")
        });
    }

    private static bool CheckChatRateLimit(string connectionId)
    {
        var now = DateTime.UtcNow;
        var queue = ChatRateLimits.GetOrAdd(connectionId, _ => new Queue<DateTime>());
        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() > ChatRateWindow)
            {
                queue.Dequeue();
            }

            if (queue.Count >= MaxMessagesPerWindow)
            {
                return false;
            }

            queue.Enqueue(now);
            return true;
        }
    }

    private string? GetCurrentUserEmail() =>
        Context.User?.FindFirstValue(ClaimTypes.Email)
        ?? Context.GetHttpContext()?.Session.GetString("Auth.UserEmail");

    private string? GetCurrentUserName() =>
        Context.User?.FindFirstValue(ClaimTypes.Name)
        ?? Context.GetHttpContext()?.Session.GetString("Auth.UserName");

    private string? GetCurrentUserRole() =>
        Context.User?.FindFirstValue(ClaimTypes.Role)
        ?? Context.GetHttpContext()?.Session.GetString("Auth.UserRole");
}
