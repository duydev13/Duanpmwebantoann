using System.Security.Claims;
using CafeWeb.Hubs;
using CafeWeb.Models;
using CafeWeb.Security;
using CafeWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace CafeWeb.Controllers;

public class OrdersController : Controller
{
    private readonly OrderRepository _orderRepository;
    private readonly IHubContext<CafeRealtimeHub> _hubContext;
    private readonly SecurityAuditService _auditService;

    public OrdersController(
        OrderRepository orderRepository,
        IHubContext<CafeRealtimeHub> hubContext,
        SecurityAuditService auditService)
    {
        _orderRepository = orderRepository;
        _hubContext = hubContext;
        _auditService = auditService;
    }

    public IActionResult Index()
    {
        var currentUserEmail = GetCurrentUserEmail();
        if (string.IsNullOrWhiteSpace(currentUserEmail))
        {
            ViewBag.IsLoggedIn = false;
            return View(Enumerable.Empty<Order>());
        }

        ViewBag.IsLoggedIn = true;
        var orders = _orderRepository.GetOrdersByUser(currentUserEmail);
        return View(orders);
    }

    [Authorize]
    public async Task<IActionResult> Details(int id)
    {
        var currentUserEmail = GetCurrentUserEmail();
        if (string.IsNullOrWhiteSpace(currentUserEmail))
        {
            return RedirectToAction("Login", "Account");
        }

        var isStaffOrAdmin = User.IsInRole(SecurityRoles.Admin) || User.IsInRole(SecurityRoles.Staff);
        var order = isStaffOrAdmin
            ? _orderRepository.GetOrder(id)
            : _orderRepository.GetOrderForUser(id, currentUserEmail);

        if (order is null)
        {
            await _auditService.LogAsync(HttpContext, "ORDER_ACCESS_DENIED", "Warning",
                $"Người dùng {currentUserEmail} cố truy cập đơn hàng #{id} không thuộc sở hữu.");
            return NotFound();
        }

        return View(order);
    }

    /// <summary>
    /// Bảng pha chế Realtime: áp dụng Least Privilege — cho phép Staff (Barista) và Admin, chặn Customer.
    /// </summary>
    [Authorize(Policy = SecurityRoles.Policies.RequireStaffOrAdmin)]
    [HttpGet]
    public IActionResult Manage()
    {
        var orders = _orderRepository.GetAllOrders();
        return View(orders);
    }

    [Authorize(Policy = SecurityRoles.Policies.RequireStaffOrAdmin)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateStatus(int orderId, string status)
    {
        var allowedStatuses = new[]
        {
            "Đang xử lý",
            "Đang pha chế",
            "Đang giao",
            "Hoàn thành",
            "Đã hủy"
        };

        if (!allowedStatuses.Contains(status))
        {
            return BadRequest(new { message = "Trạng thái không hợp lệ." });
        }

        var updatedOrder = _orderRepository.UpdateOrderStatus(orderId, status);
        if (updatedOrder is null)
        {
            return NotFound(new { message = $"Không tìm thấy đơn hàng #{orderId}." });
        }

        await _auditService.LogAsync(HttpContext, "ORDER_STATUS_UPDATED", "Info",
            $"Cập nhật đơn hàng #{orderId} sang trạng thái \"{status}\".");

        var payload = new
        {
            orderId = updatedOrder.OrderId,
            status = updatedOrder.Status,
            transactionNo = updatedOrder.VnPayTransactionNo,
            paidAt = updatedOrder.PaidAt?.ToString("dd/MM/yyyy HH:mm:ss"),
            isPaid = updatedOrder.PaidAt.HasValue || updatedOrder.Status.Contains("Đã thanh toán"),
            updatedAt = DateTime.Now.ToString("HH:mm:ss")
        };

        await _hubContext.Clients.Group(CafeRealtimeHub.OrderGroup(updatedOrder.OrderId))
            .SendAsync("OrderStatusUpdated", payload);
        await _hubContext.Clients.Group(CafeRealtimeHub.BaristaGroup)
            .SendAsync("OrderStatusUpdated", payload);

        if (!string.IsNullOrWhiteSpace(updatedOrder.UserEmail))
        {
            await _hubContext.Clients.Group(CafeRealtimeHub.UserGroup(updatedOrder.UserEmail))
                .SendAsync("OrderStatusUpdated", payload);
        }

        if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
        {
            return Json(payload);
        }

        TempData["AuthMessage"] = $"Đã cập nhật đơn hàng #{orderId} sang trạng thái \"{status}\".";
        return RedirectToAction("Manage");
    }

    private string? GetCurrentUserEmail() =>
        User.FindFirstValue(ClaimTypes.Email) ?? HttpContext.Session.GetString("Auth.UserEmail");
}
