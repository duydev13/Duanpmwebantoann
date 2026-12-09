using System.Net;
using System.Security.Claims;
using System.Text.Json;
using CafeWeb.Data;
using CafeWeb.Models;
using CafeWeb.Security;
using CafeWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CafeWeb.Controllers;

/// <summary>
/// Trung tâm quản trị & bảo mật hệ thống — chỉ dành riêng cho vai trò Admin (Least Privilege).
/// </summary>
[Authorize(Policy = SecurityRoles.Policies.RequireAdmin)]
public class AdminController : Controller
{
    private readonly CafeDbContext _db;
    private readonly ProductRepository _productRepository;
    private readonly UserRepository _userRepository;
    private readonly TotpService _totpService;
    private readonly SecurityAuditService _auditService;
    private readonly IpBlacklistService _blacklistService;
    private readonly DatabaseBackupService _backupService;

    public AdminController(
        CafeDbContext db,
        ProductRepository productRepository,
        UserRepository userRepository,
        TotpService totpService,
        SecurityAuditService auditService,
        IpBlacklistService blacklistService,
        DatabaseBackupService backupService)
    {
        _db = db;
        _productRepository = productRepository;
        _userRepository = userRepository;
        _totpService = totpService;
        _auditService = auditService;
        _blacklistService = blacklistService;
        _backupService = backupService;
    }

    [HttpGet]
    public async Task<IActionResult> Dashboard()
    {
        var since24h = DateTime.UtcNow.AddHours(-24);
        ViewBag.TotalUsers = await _db.Users.CountAsync();
        ViewBag.TotalProducts = await _db.Products.CountAsync();
        ViewBag.TotalOrders = await _db.Orders.CountAsync();
        ViewBag.FailedLogins24h = await _db.SecurityAuditLogs.CountAsync(l =>
            l.TimestampUtc >= since24h &&
            (l.EventType == "LOGIN_FAILED" || l.EventType == "LOGIN_2FA_FAILED" || l.EventType == "LOGIN_LOCKED_OUT"));
        ViewBag.WafBlocks24h = await _db.SecurityAuditLogs.CountAsync(l =>
            l.TimestampUtc >= since24h && l.EventType.StartsWith("WAF_"));
        ViewBag.ActiveBlockedIps = (await _blacklistService.GetAllBlockedIpsAsync()).Count(b => b.IsCurrentlyActive);
        ViewBag.Backups = _backupService.ListBackups();

        var recentAlerts = await _auditService.GetRecentLogsAsync(take: 15);
        return View(recentAlerts);
    }

    // ==================== QUẢN LÝ SẢN PHẨM (ADMIN ONLY) ====================

    [HttpGet]
    public IActionResult Products()
    {
        var products = _productRepository.GetProducts();
        return View(products);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateProduct(ProductViewModel model)
    {
        if (!ModelState.IsValid || !ProductViewModel.IsSafeImageUrl(model.ImageUrl))
        {
            TempData["AdminError"] = "Dữ liệu sản phẩm không hợp lệ (đường dẫn ảnh phải bắt đầu bằng https:// hoặc / để chống Mixed Content và XSS).";
            return RedirectToAction(nameof(Products));
        }

        var created = _productRepository.AddProduct(new CoffeeProduct
        {
            Name = model.Name.Trim(),
            Description = model.Description.Trim(),
            Price = model.Price,
            ImageUrl = model.ImageUrl.Trim()
        });

        await _auditService.LogAsync(HttpContext, "PRODUCT_CREATED", "Info",
            $"Admin thêm sản phẩm mới #{created.Id}: {created.Name} ({created.Price:N0} ₫).");

        TempData["AuthMessage"] = $"Đã thêm sản phẩm \"{created.Name}\".";
        return RedirectToAction(nameof(Products));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditProduct(ProductViewModel model)
    {
        if (!ModelState.IsValid || !ProductViewModel.IsSafeImageUrl(model.ImageUrl))
        {
            TempData["AdminError"] = "Thông tin cập nhật không hợp lệ (URL ảnh bắt buộc dùng HTTPS hoặc đường dẫn nội bộ).";
            return RedirectToAction(nameof(Products));
        }

        var updated = _productRepository.UpdateProduct(new CoffeeProduct
        {
            Id = model.Id,
            Name = model.Name.Trim(),
            Description = model.Description.Trim(),
            Price = model.Price,
            ImageUrl = model.ImageUrl.Trim()
        });

        if (!updated)
        {
            TempData["AdminError"] = $"Không tìm thấy sản phẩm #{model.Id}.";
            return RedirectToAction(nameof(Products));
        }

        await _auditService.LogAsync(HttpContext, "PRODUCT_UPDATED", "Info",
            $"Admin cập nhật sản phẩm #{model.Id}: {model.Name} ({model.Price:N0} ₫).");

        TempData["AuthMessage"] = $"Đã cập nhật sản phẩm #{model.Id}.";
        return RedirectToAction(nameof(Products));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteProduct(int id)
    {
        var deleted = _productRepository.DeleteProduct(id);
        if (deleted is null)
        {
            TempData["AdminError"] = $"Không tìm thấy sản phẩm #{id}.";
            return RedirectToAction(nameof(Products));
        }

        await _auditService.LogAsync(HttpContext, "PRODUCT_DELETED", "Warning",
            $"Admin xóa sản phẩm #{deleted.Id}: {deleted.Name}.");

        TempData["AuthMessage"] = $"Đã xóa sản phẩm \"{deleted.Name}\".";
        return RedirectToAction(nameof(Products));
    }

    // ==================== QUẢN LÝ NGƯỜI DÙNG & PHÂN QUYỀN RBAC ====================

    [HttpGet]
    public IActionResult Users()
    {
        var users = _userRepository.GetAllUsers();
        return View(users);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateUserRole(Guid userId, string role)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.Equals(currentUserId, userId.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            TempData["AdminError"] = "Không thể tự thay đổi vai trò của chính mình để tránh mất quyền quản trị hệ thống.";
            return RedirectToAction(nameof(Users));
        }

        var target = _userRepository.GetById(userId);
        if (target is null || !_userRepository.UpdateUserRole(userId, role, _totpService))
        {
            TempData["AdminError"] = "Cập nhật vai trò thất bại.";
            return RedirectToAction(nameof(Users));
        }

        var normalized = SecurityRoles.Normalize(role);
        await _auditService.LogAsync(HttpContext, "USER_ROLE_CHANGED", "Warning",
            $"Admin thay đổi vai trò tài khoản {target.Email} từ {target.Role} -> {normalized}.");

        TempData["AuthMessage"] = $"Đã cập nhật vai trò của {target.Email} thành {normalized}.";
        return RedirectToAction(nameof(Users));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleUserActive(Guid userId)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.Equals(currentUserId, userId.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            TempData["AdminError"] = "Không thể tự vô hiệu hóa tài khoản Admin đang đăng nhập.";
            return RedirectToAction(nameof(Users));
        }

        var target = _userRepository.GetById(userId);
        if (target is null || !_userRepository.ToggleUserActive(userId, out var isNowActive))
        {
            TempData["AdminError"] = "Không tìm thấy người dùng.";
            return RedirectToAction(nameof(Users));
        }

        await _auditService.LogAsync(HttpContext, "USER_STATUS_CHANGED", "Warning",
            $"Admin {(isNowActive ? "kích hoạt lại" : "vô hiệu hóa")} tài khoản {target.Email}.");

        TempData["AuthMessage"] = $"Đã {(isNowActive ? "kích hoạt" : "vô hiệu hóa")} tài khoản {target.Email}.";
        return RedirectToAction(nameof(Users));
    }

    // ==================== NHẬT KÝ BẢO MẬT (AUDIT LOGS / SIEM) ====================

    [HttpGet]
    public async Task<IActionResult> AuditLogs(string? severity = null, string? eventType = null)
    {
        ViewBag.SelectedSeverity = severity;
        ViewBag.SelectedEventType = eventType;
        var logs = await _auditService.GetRecentLogsAsync(200, severity, eventType);
        return View(logs);
    }

    [HttpGet]
    public async Task<IActionResult> ExportAuditLogs()
    {
        var logs = await _auditService.GetRecentLogsAsync(500);
        var json = JsonSerializer.Serialize(logs, new JsonSerializerOptions { WriteIndented = true });
        var bytes = System.Text.Encoding.UTF8.GetBytes(json);

        await _auditService.LogAsync(HttpContext, "AUDIT_LOG_EXPORTED", "Info",
            $"Admin xuất {logs.Count} dòng nhật ký bảo mật phục vụ audit.");

        return File(bytes, "application/json", $"cafeweb-audit-logs-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
    }

    // ==================== QUẢN LÝ WAF & IP BLACKLIST ====================

    [HttpGet]
    public async Task<IActionResult> Security()
    {
        var blockedIps = await _blacklistService.GetAllBlockedIpsAsync();
        return View(blockedIps);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BlockIp(string ipAddress, string reason, int durationMinutes = 60, bool isPermanent = false)
    {
        if (string.IsNullOrWhiteSpace(ipAddress) || !IPAddress.TryParse(ipAddress.Trim(), out _))
        {
            TempData["AdminError"] = "Địa chỉ IP không hợp lệ.";
            return RedirectToAction(nameof(Security));
        }

        var currentIp = SecurityAuditService.GetClientIp(HttpContext);
        if (string.Equals(ipAddress.Trim(), currentIp, StringComparison.OrdinalIgnoreCase))
        {
            TempData["AdminError"] = "Không thể tự chặn địa chỉ IP đang sử dụng phiên quản trị hiện tại.";
            return RedirectToAction(nameof(Security));
        }

        await _blacklistService.BlockIpAsync(
            ipAddress.Trim(),
            string.IsNullOrWhiteSpace(reason) ? "Chặn thủ công bởi Quản trị viên" : reason.Trim(),
            TimeSpan.FromMinutes(Math.Clamp(durationMinutes, 5, 43200)),
            isPermanent,
            User.FindFirstValue(ClaimTypes.Email) ?? "Admin",
            violationCount: 1,
            httpContext: HttpContext);

        TempData["AuthMessage"] = $"Đã thêm IP {ipAddress.Trim()} vào danh sách chặn WAF.";
        return RedirectToAction(nameof(Security));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UnblockIp(int id)
    {
        await _blacklistService.UnblockIpAsync(id, HttpContext);
        TempData["AuthMessage"] = "Đã gỡ chặn IP thành công.";
        return RedirectToAction(nameof(Security));
    }

    // ==================== SAO LƯU & KIỂM TRA TOÀN VẸN DỮ LIỆU ====================

    [HttpGet]
    public IActionResult Backup()
    {
        ViewBag.BackupDirectory = _backupService.BackupDirectory;
        var backups = _backupService.ListBackups();
        return View(backups);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateBackup()
    {
        try
        {
            var info = await _backupService.CreateBackupAsync(HttpContext);
            TempData["AuthMessage"] = $"Sao lưu thành công: {info.FileName} ({info.SizeBytes:N0} bytes) — SHA-256 đã được tạo.";
        }
        catch (Exception ex)
        {
            TempData["AdminError"] = $"Lỗi khi tạo bản sao lưu: {ex.Message}";
        }

        return RedirectToAction(nameof(Backup));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyBackup(string fileName)
    {
        var (isValid, message) = await _backupService.VerifyBackupArchiveAsync(fileName, HttpContext);
        if (isValid)
        {
            TempData["AuthMessage"] = message;
        }
        else
        {
            TempData["AdminError"] = message;
        }

        return RedirectToAction(nameof(Backup));
    }
}
