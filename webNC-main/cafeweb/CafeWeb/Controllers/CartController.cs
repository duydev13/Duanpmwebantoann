using System.Security.Claims;
using System.Text.Json;
using CafeWeb.Hubs;
using CafeWeb.Models;
using CafeWeb.Security;
using CafeWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace CafeWeb.Controllers;

public class CartController : Controller
{
    private const string GuestPendingVnPayOrderKey = "Guest.PendingVnPayOrder";

    private readonly ProductRepository _productRepository;
    private readonly OrderRepository _orderRepository;
    private readonly VnPayService _vnPayService;
    private readonly IHubContext<CafeRealtimeHub> _hubContext;
    private readonly SecurityAuditService _auditService;

    public CartController(
        ProductRepository productRepository,
        OrderRepository orderRepository,
        VnPayService vnPayService,
        IHubContext<CafeRealtimeHub> hubContext,
        SecurityAuditService auditService)
    {
        _productRepository = productRepository;
        _orderRepository = orderRepository;
        _vnPayService = vnPayService;
        _hubContext = hubContext;
        _auditService = auditService;
    }

    public IActionResult Index()
    {
        var items = CartService.GetCartItems(HttpContext);
        return View(items);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(int productId, int quantity = 1)
    {
        if (quantity < CartService.MinQuantity || quantity > CartService.MaxQuantityPerItem)
        {
            await _auditService.LogAsync(HttpContext, "CART_INVALID_QUANTITY", "Warning",
                $"Phát hiện số lượng giỏ hàng không hợp lệ ({quantity}) cho sản phẩm #{productId}.");
            TempData["ErrorMessage"] = $"Số lượng mỗi món phải từ {CartService.MinQuantity} đến {CartService.MaxQuantityPerItem}.";
            return RedirectToAction("Index", "Products");
        }

        var product = _productRepository.GetProduct(productId);
        if (product is null)
        {
            return NotFound();
        }

        CartService.AddToCart(HttpContext, product, quantity);
        TempData["SuccessMessage"] = "Sản phẩm đã được thêm vào giỏ hàng.";
        return RedirectToAction("Index");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Remove(int productId)
    {
        CartService.RemoveFromCart(HttpContext, productId);
        return RedirectToAction("Index");
    }

    public IActionResult Checkout()
    {
        var items = CartService.GetCartItems(HttpContext);
        if (!items.Any())
        {
            TempData["ErrorMessage"] = "Giỏ hàng đang trống.";
            return RedirectToAction("Index");
        }

        var currentUserEmail = GetCurrentUserEmail();
        ViewBag.IsLoggedIn = !string.IsNullOrWhiteSpace(currentUserEmail);
        ViewBag.CartItems = items;
        ViewBag.CartTotal = items.Sum(item => item.Total);

        var model = new CheckoutModel
        {
            CustomerName = GetCurrentUserName() ?? string.Empty
        };
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Checkout(CheckoutModel model)
    {
        var sessionItems = CartService.GetCartItems(HttpContext);
        if (!sessionItems.Any())
        {
            TempData["ErrorMessage"] = "Giỏ hàng đang trống.";
            return RedirectToAction("Index");
        }

        // Đối chiếu lại đơn giá thực tế từ Database để chống giả mạo giá trong Session
        var verifiedItems = new List<OrderItem>();
        foreach (var item in sessionItems)
        {
            var dbProduct = _productRepository.GetProduct(item.ProductId);
            if (dbProduct is null || item.Quantity < CartService.MinQuantity)
            {
                continue;
            }

            verifiedItems.Add(new OrderItem
            {
                ProductId = dbProduct.Id,
                Name = dbProduct.Name,
                Price = dbProduct.Price,
                Quantity = Math.Clamp(item.Quantity, CartService.MinQuantity, CartService.MaxQuantityPerItem)
            });
        }

        if (!verifiedItems.Any())
        {
            TempData["ErrorMessage"] = "Không có sản phẩm hợp lệ trong giỏ hàng.";
            return RedirectToAction("Index");
        }

        var currentUserEmail = GetCurrentUserEmail();
        var isLoggedIn = !string.IsNullOrWhiteSpace(currentUserEmail);

        if (!ModelState.IsValid)
        {
            ViewBag.IsLoggedIn = isLoggedIn;
            ViewBag.CartItems = sessionItems;
            ViewBag.CartTotal = verifiedItems.Sum(item => item.Total);
            return View(model);
        }

        var order = new Order
        {
            UserEmail = isLoggedIn ? currentUserEmail : null,
            CustomerName = model.CustomerName.Trim(),
            Phone = model.Phone.Trim(),
            Address = model.Address.Trim(),
            PaymentMethod = model.PaymentMethod,
            CreatedAt = DateTime.Now,
            Items = verifiedItems
        };

        if (order.IsVnPay)
        {
            if (!_vnPayService.IsConfigured)
            {
                ModelState.AddModelError(nameof(model.PaymentMethod),
                    "Chưa cấu hình cổng thanh toán VNPay.");
                ViewBag.IsLoggedIn = isLoggedIn;
                ViewBag.CartItems = sessionItems;
                ViewBag.CartTotal = order.Total;
                return View(model);
            }

            order.Status = "Chờ thanh toán VNPay";
            string paymentUrl;

            if (isLoggedIn)
            {
                _orderRepository.AddOrder(order);
                await _auditService.LogAsync(HttpContext, "ORDER_CREATED", "Info",
                    $"Tạo đơn hàng #{order.OrderId} (VNPay, tổng {order.Total:N0} ₫).");
                await BroadcastOrderCreatedAsync(order);
                paymentUrl = _vnPayService.CreatePaymentUrl(order, HttpContext);
            }
            else
            {
                var guestTxnRef = $"G{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
                HttpContext.Session.SetString(GuestPendingVnPayOrderKey, JsonSerializer.Serialize(order));
                await BroadcastGuestOrderAlertAsync(order);
                paymentUrl = _vnPayService.CreatePaymentUrl(order, HttpContext, guestTxnRef);
            }

            CartService.ClearCart(HttpContext);
            return Redirect(paymentUrl);
        }

        order.Status = "Đang xử lý";
        if (isLoggedIn)
        {
            _orderRepository.AddOrder(order);
            await _auditService.LogAsync(HttpContext, "ORDER_CREATED", "Info",
                $"Tạo đơn hàng #{order.OrderId} (Tiền mặt, tổng {order.Total:N0} ₫).");
            await BroadcastOrderCreatedAsync(order);
        }
        else
        {
            await BroadcastGuestOrderAlertAsync(order);
        }

        CartService.ClearCart(HttpContext);
        return View("Confirmation", order);
    }

    [HttpGet]
    public IActionResult VnPayMock()
    {
        if (!_vnPayService.IsMockMode || !_vnPayService.ValidateSignature(Request.Query))
        {
            return BadRequest("Yêu cầu VNPay Sandbox giả lập không hợp lệ.");
        }

        var txnRef = Request.Query["vnp_TxnRef"].ToString();
        var rawAmount = Request.Query["vnp_Amount"].ToString();
        var orderInfo = Request.Query["vnp_OrderInfo"].ToString();
        var returnUrl = Request.Query["vnp_ReturnUrl"].ToString();
        long.TryParse(rawAmount, out var amountVndX100);

        var safeReturnUrl = Url.IsLocalUrl(returnUrl) ||
                            returnUrl.StartsWith($"{Request.Scheme}://{Request.Host}/", StringComparison.OrdinalIgnoreCase)
            ? returnUrl
            : Url.Action("VnPayReturn", "Cart", null, Request.Scheme)!;

        var qrPayload = _vnPayService.CreateMockReturnUrl(
            safeReturnUrl,
            txnRef,
            rawAmount,
            orderInfo,
            "VNPAYQR",
            "00");

        ViewBag.TxnRef = txnRef;
        ViewBag.RawAmount = rawAmount;
        ViewBag.DisplayAmount = amountVndX100 / 100m;
        ViewBag.OrderInfo = orderInfo;
        ViewBag.ReturnUrl = safeReturnUrl;
        ViewBag.TmnCode = Request.Query["vnp_TmnCode"].ToString();
        ViewBag.VnPayQrDataUri = _vnPayService.GenerateQrPngDataUri(qrPayload);
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult VnPayMockComplete(
        string txnRef,
        string rawAmount,
        string orderInfo,
        string returnUrl,
        string bankCode,
        string responseCode)
    {
        if (!_vnPayService.IsMockMode)
        {
            return BadRequest();
        }

        var safeReturnUrl = Url.IsLocalUrl(returnUrl) ||
                            returnUrl.StartsWith($"{Request.Scheme}://{Request.Host}/", StringComparison.OrdinalIgnoreCase)
            ? returnUrl
            : Url.Action("VnPayReturn", "Cart", null, Request.Scheme)!;

        var callbackUrl = _vnPayService.CreateMockReturnUrl(
            safeReturnUrl,
            txnRef,
            rawAmount,
            orderInfo,
            bankCode,
            responseCode);

        return Redirect(callbackUrl);
    }

    [HttpGet]
    public async Task<IActionResult> VnPayReturn()
    {
        // Kiểm tra chữ ký HMAC-SHA512 TRƯỚC KHI truy vấn hoặc hiển thị bất kỳ thông tin đơn hàng nào (chống IDOR & giả mạo)
        if (!_vnPayService.ValidateSignature(Request.Query))
        {
            await _auditService.LogAsync(HttpContext, "VNPAY_INVALID_SIGNATURE", "Critical",
                $"Phát hiện chữ ký VNPay Return không hợp lệ cho TxnRef={Request.Query["vnp_TxnRef"]}.");
            TempData["ErrorMessage"] = "Xác thực chữ ký thanh toán từ VNPay không hợp lệ.";
            return RedirectToAction("Index", "Orders");
        }

        var txnRef = Request.Query["vnp_TxnRef"].ToString();
        var responseCode = Request.Query["vnp_ResponseCode"].ToString();
        var transactionStatus = Request.Query["vnp_TransactionStatus"].ToString();
        var transactionNo = Request.Query["vnp_TransactionNo"].ToString();

        if (txnRef.StartsWith("G", StringComparison.OrdinalIgnoreCase))
        {
            return HandleGuestVnPayReturn(responseCode, transactionStatus, transactionNo);
        }

        var orderIdPart = txnRef.Split('_')[0];
        if (!int.TryParse(orderIdPart, out var orderId))
        {
            TempData["ErrorMessage"] = "Không xác định được mã đơn hàng từ VNPay.";
            return RedirectToAction("Index", "Orders");
        }

        var order = _orderRepository.GetOrder(orderId);
        if (order is null)
        {
            TempData["ErrorMessage"] = $"Không tìm thấy đơn hàng #{orderId}.";
            return RedirectToAction("Index", "Orders");
        }

        // Kiểm tra đối khớp số tiền giao dịch (chống sửa tham số vnp_Amount)
        var expectedAmount = decimal.ToInt64(decimal.Round(order.Total, 0, MidpointRounding.AwayFromZero)) * 100;
        if (!long.TryParse(Request.Query["vnp_Amount"].ToString(), out var vnpAmount) || vnpAmount != expectedAmount)
        {
            await _auditService.LogAsync(HttpContext, "VNPAY_AMOUNT_MISMATCH", "Critical",
                $"Số tiền VNPay ({vnpAmount}) không khớp với đơn #{orderId} ({expectedAmount}).");
            TempData["ErrorMessage"] = "Số tiền giao dịch VNPay không khớp với đơn hàng.";
            return RedirectToAction("Index", "Orders");
        }

        // Kiểm tra quyền sở hữu đơn hàng trước khi hiển thị chi tiết khách hàng (chống IDOR)
        var currentUserEmail = GetCurrentUserEmail();
        var isPrivileged = User.IsInRole(SecurityRoles.Admin) || User.IsInRole(SecurityRoles.Staff);
        if (!isPrivileged && !string.Equals(order.UserEmail, currentUserEmail, StringComparison.OrdinalIgnoreCase))
        {
            await _auditService.LogAsync(HttpContext, "VNPAY_RETURN_IDOR_BLOCKED", "Warning",
                $"Chặn truy cập trái phép vào trang xác nhận đơn #{orderId}.");
            return RedirectToAction("AccessDenied", "Account");
        }

        if (responseCode == "00" && transactionStatus == "00")
        {
            _orderRepository.UpdateVnPayResult(
                orderId,
                "Đã thanh toán (VNPay)",
                transactionNo,
                responseCode,
                DateTime.Now);

            var successMessage = $"Thanh toán thành công đơn hàng #{orderId} qua VNPay ({order.Total:N0} ₫). Mã giao dịch: {transactionNo}.";
            TempData["AuthMessage"] = successMessage;
            ViewBag.PaymentSuccess = successMessage;
        }
        else
        {
            _orderRepository.UpdateVnPayResult(
                orderId,
                $"Thanh toán VNPay thất bại (mã {responseCode})",
                transactionNo,
                responseCode,
                null);
            ViewBag.PaymentError = $"Giao dịch VNPay chưa hoàn tất (mã phản hồi: {responseCode}).";
        }

        var updatedOrder = _orderRepository.GetOrder(orderId);
        if (updatedOrder is not null)
        {
            await BroadcastOrderStatusUpdatedAsync(updatedOrder);
        }

        return View("Confirmation", updatedOrder);
    }

    [Authorize]
    [HttpGet]
    public IActionResult OrderStatus(int id)
    {
        var currentUserEmail = GetCurrentUserEmail();
        if (string.IsNullOrWhiteSpace(currentUserEmail))
        {
            return Unauthorized();
        }

        var isPrivileged = User.IsInRole(SecurityRoles.Admin) || User.IsInRole(SecurityRoles.Staff);
        var order = isPrivileged
            ? _orderRepository.GetOrder(id)
            : _orderRepository.GetOrderForUser(id, currentUserEmail);

        if (order is null)
        {
            return NotFound();
        }

        return Json(new
        {
            orderId = order.OrderId,
            status = order.Status,
            isPaid = order.PaidAt.HasValue || order.Status.Contains("Đã thanh toán"),
            transactionNo = order.VnPayTransactionNo,
            paidAt = order.PaidAt?.ToString("dd/MM/yyyy HH:mm:ss")
        });
    }

    [HttpGet]
    public async Task<IActionResult> VnPayIpn()
    {
        if (!_vnPayService.ValidateSignature(Request.Query))
        {
            await _auditService.LogAsync(HttpContext, "VNPAY_IPN_INVALID_SIGNATURE", "Critical",
                "IPN VNPay có chữ ký không hợp lệ.");
            return Json(new { RspCode = "97", Message = "Invalid signature" });
        }

        var txnRef = Request.Query["vnp_TxnRef"].ToString();
        if (txnRef.StartsWith("G", StringComparison.OrdinalIgnoreCase))
        {
            return Json(new { RspCode = "00", Message = "Confirm Success" });
        }

        var orderIdPart = txnRef.Split('_')[0];
        if (!int.TryParse(orderIdPart, out var orderId))
        {
            return Json(new { RspCode = "01", Message = "Order not found" });
        }

        var order = _orderRepository.GetOrder(orderId);
        if (order is null)
        {
            return Json(new { RspCode = "01", Message = "Order not found" });
        }

        if (!long.TryParse(Request.Query["vnp_Amount"].ToString(), out var vnpAmount))
        {
            return Json(new { RspCode = "04", Message = "Invalid amount" });
        }

        var expectedAmount = decimal.ToInt64(decimal.Round(order.Total, 0, MidpointRounding.AwayFromZero)) * 100;
        if (vnpAmount != expectedAmount)
        {
            return Json(new { RspCode = "04", Message = "Invalid amount" });
        }

        if (order.VnPayResponseCode == "00")
        {
            return Json(new { RspCode = "02", Message = "Order already confirmed" });
        }

        var responseCode = Request.Query["vnp_ResponseCode"].ToString();
        var transactionStatus = Request.Query["vnp_TransactionStatus"].ToString();
        var transactionNo = Request.Query["vnp_TransactionNo"].ToString();

        if (responseCode == "00" && transactionStatus == "00")
        {
            _orderRepository.UpdateVnPayResult(
                orderId,
                "Đã thanh toán (VNPay)",
                transactionNo,
                responseCode,
                DateTime.Now);
        }
        else
        {
            _orderRepository.UpdateVnPayResult(
                orderId,
                $"Thanh toán VNPay thất bại (mã {responseCode})",
                transactionNo,
                responseCode,
                null);
        }

        var updatedOrder = _orderRepository.GetOrder(orderId);
        if (updatedOrder is not null)
        {
            await BroadcastOrderStatusUpdatedAsync(updatedOrder);
        }

        return Json(new { RspCode = "00", Message = "Confirm Success" });
    }

    private IActionResult HandleGuestVnPayReturn(string responseCode, string transactionStatus, string transactionNo)
    {
        var pendingJson = HttpContext.Session.GetString(GuestPendingVnPayOrderKey);
        HttpContext.Session.Remove(GuestPendingVnPayOrderKey);

        Order? order = null;
        if (!string.IsNullOrWhiteSpace(pendingJson))
        {
            order = JsonSerializer.Deserialize<Order>(pendingJson);
        }

        order ??= new Order
        {
            CustomerName = "Khách lẻ",
            PaymentMethod = "VNPay",
            CreatedAt = DateTime.Now
        };

        order.UserEmail = null;
        order.OrderId = 0;
        order.VnPayTransactionNo = transactionNo;
        order.VnPayResponseCode = responseCode;

        if (responseCode == "00" && transactionStatus == "00")
        {
            order.Status = "Đã thanh toán (VNPay)";
            order.PaidAt = DateTime.Now;
            var successMessage = $"Thanh toán thành công qua VNPay ({order.Total:N0} ₫). Mã giao dịch: {transactionNo}.";
            TempData["AuthMessage"] = successMessage;
            ViewBag.PaymentSuccess = successMessage;
        }
        else
        {
            order.Status = $"Thanh toán VNPay thất bại (mã {responseCode})";
            ViewBag.PaymentError = $"Giao dịch VNPay chưa hoàn tất (mã phản hồi: {responseCode}).";
        }

        return View("Confirmation", order);
    }

    private string? GetCurrentUserEmail() =>
        User.FindFirstValue(ClaimTypes.Email) ?? HttpContext.Session.GetString("Auth.UserEmail");

    private string? GetCurrentUserName() =>
        User.FindFirstValue(ClaimTypes.Name) ?? HttpContext.Session.GetString("Auth.UserName");

    private async Task BroadcastOrderCreatedAsync(Order order)
    {
        var payload = new
        {
            orderId = order.OrderId,
            customerName = order.CustomerName,
            userEmail = order.UserEmail ?? "",
            paymentMethod = order.IsVnPay ? "VNPay" : "Tiền mặt",
            status = order.Status,
            total = order.Total,
            itemCount = order.Items.Sum(i => i.Quantity),
            createdAt = order.CreatedAt.ToString("dd/MM/yyyy HH:mm")
        };

        await _hubContext.Clients.Group(CafeRealtimeHub.BaristaGroup).SendAsync("OrderCreated", payload);
        await _hubContext.Clients.Group(CafeRealtimeHub.BaristaGroup).SendAsync("NewOrderAlert", new
        {
            message = $"Đơn hàng mới #{order.OrderId} ({payload.itemCount} món) vừa được đặt!"
        });
    }

    private Task BroadcastGuestOrderAlertAsync(Order order)
    {
        var count = order.Items.Sum(i => i.Quantity);
        return _hubContext.Clients.Group(CafeRealtimeHub.BaristaGroup).SendAsync("NewOrderAlert", new
        {
            message = $"Vừa có khách lẻ đặt {count} món tại Cà Phê Nắng!"
        });
    }

    private async Task BroadcastOrderStatusUpdatedAsync(Order order)
    {
        var payload = new
        {
            orderId = order.OrderId,
            status = order.Status,
            transactionNo = order.VnPayTransactionNo,
            paidAt = order.PaidAt?.ToString("dd/MM/yyyy HH:mm:ss"),
            isPaid = order.PaidAt.HasValue || order.Status.Contains("Đã thanh toán"),
            updatedAt = DateTime.Now.ToString("HH:mm:ss")
        };

        await _hubContext.Clients.Group(CafeRealtimeHub.OrderGroup(order.OrderId)).SendAsync("OrderStatusUpdated", payload);
        await _hubContext.Clients.Group(CafeRealtimeHub.BaristaGroup).SendAsync("OrderStatusUpdated", payload);
        if (!string.IsNullOrWhiteSpace(order.UserEmail))
        {
            await _hubContext.Clients.Group(CafeRealtimeHub.UserGroup(order.UserEmail)).SendAsync("OrderStatusUpdated", payload);
        }
    }
}
