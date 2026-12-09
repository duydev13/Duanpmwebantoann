using System.Security.Claims;
using CafeWeb.Models;
using CafeWeb.Security;
using CafeWeb.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CafeWeb.Controllers;

public class AccountController : Controller
{
    private const string SessionUserNameKey = "Auth.UserName";
    private const string SessionUserEmailKey = "Auth.UserEmail";
    private const string SessionUserRoleKey = "Auth.UserRole";
    private const string SessionPending2FaUserIdKey = "Auth.Pending2FaUserId";
    private const string SessionSetup2FaSecretKey = "Auth.Setup2FaSecret";

    private readonly UserRepository _userRepository;
    private readonly TotpService _totpService;
    private readonly SecurityAuditService _auditService;
    private readonly IWebHostEnvironment _env;

    public AccountController(
        UserRepository userRepository,
        TotpService totpService,
        SecurityAuditService auditService,
        IWebHostEnvironment env)
    {
        _userRepository = userRepository;
        _totpService = totpService;
        _auditService = auditService;
        _env = env;
    }

    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Home");
        }

        ViewBag.ReturnUrl = returnUrl;
        return View(new LoginViewModel());
    }

    [HttpPost]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
    {
        ViewBag.ReturnUrl = returnUrl;
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = _userRepository.ValidateCredentialsWithLockout(model.Email, model.Password);

        if (result.Status == CredentialCheckStatus.Disabled)
        {
            await _auditService.LogAsync(HttpContext, "LOGIN_DISABLED_ACCOUNT", "Warning",
                $"Tài khoản bị vô hiệu hóa thử đăng nhập: {model.Email}", model.Email, result.User?.Role ?? "Unknown");
            ModelState.AddModelError(string.Empty, "Tài khoản này đã bị vô hiệu hóa. Vui lòng liên hệ Quản trị viên.");
            return View(model);
        }

        if (result.Status == CredentialCheckStatus.LockedOut)
        {
            await _auditService.LogAsync(HttpContext, "LOGIN_LOCKED_OUT", "Critical",
                $"Tài khoản {model.Email} bị tạm khóa do nhập sai mật khẩu nhiều lần.", model.Email, result.User?.Role ?? "Unknown");
            ModelState.AddModelError(string.Empty,
                $"Tài khoản đang bị tạm khóa để chống Brute-force. Vui lòng thử lại sau {result.RemainingLockoutMinutes ?? 15} phút.");
            return View(model);
        }

        if (result.Status != CredentialCheckStatus.Success || result.User is null)
        {
            await _auditService.LogAsync(HttpContext, "LOGIN_FAILED", "Warning",
                $"Đăng nhập thất bại cho email: {model.Email}", model.Email, result.User?.Role ?? "Guest");
            ModelState.AddModelError(string.Empty, "Email hoặc mật khẩu chưa đúng.");
            return View(model);
        }

        var user = result.User;

        // Tài khoản Admin bắt buộc MFA/2FA (và mọi tài khoản đã kích hoạt 2FA)
        var requires2Fa = user.IsTwoFactorEnabled ||
                          string.Equals(user.Role, SecurityRoles.Admin, StringComparison.OrdinalIgnoreCase);

        if (requires2Fa && !string.IsNullOrWhiteSpace(user.TwoFactorSecret))
        {
            HttpContext.Session.SetString(SessionPending2FaUserIdKey, user.Id.ToString());
            await _auditService.LogAsync(HttpContext, "LOGIN_2FA_CHALLENGE", "Info",
                $"Xác thực bước 1 thành công, chuyển sang kiểm tra MFA/2FA cho {user.Email}.", user.Email, user.Role);
            return RedirectToAction(nameof(VerifyTwoFactor));
        }

        await SignInUserAsync(user);
        await _auditService.LogAsync(HttpContext, "LOGIN_SUCCESS", "Info",
            $"Đăng nhập thành công với vai trò {user.Role}.", user.Email, user.Role);

        if (user.IsPasswordExpired)
        {
            TempData["AuthMessage"] = "Cảnh báo bảo mật: Mật khẩu của bạn đã quá 90 ngày, vui lòng đổi mật khẩu mới.";
            return RedirectToAction(nameof(Security));
        }

        TempData["AuthMessage"] = $"Chào mừng {user.FullName} ({user.Role}) quay lại.";
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return Redirect(returnUrl);
        }

        return RedirectToAction("Index", "Home");
    }

    [HttpGet]
    public IActionResult VerifyTwoFactor()
    {
        var pendingUser = GetPendingTwoFactorUser();
        if (pendingUser is null || string.IsNullOrWhiteSpace(pendingUser.TwoFactorSecret))
        {
            return RedirectToAction(nameof(Login));
        }

        PopulateTwoFactorViewBag(pendingUser);
        return View(new VerifyTwoFactorViewModel());
    }

    [HttpPost]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyTwoFactor(VerifyTwoFactorViewModel model)
    {
        var pendingUser = GetPendingTwoFactorUser();
        if (pendingUser is null || string.IsNullOrWhiteSpace(pendingUser.TwoFactorSecret))
        {
            return RedirectToAction(nameof(Login));
        }

        if (!ModelState.IsValid)
        {
            PopulateTwoFactorViewBag(pendingUser);
            return View(model);
        }

        var isValid = model.UseBackupCode
            ? _userRepository.ConsumeBackupCode(pendingUser.Id, model.Code)
            : _totpService.VerifyCode(pendingUser.TwoFactorSecret, model.Code);

        if (!isValid)
        {
            await _auditService.LogAsync(HttpContext, "LOGIN_2FA_FAILED", "Warning",
                $"Nhập sai mã xác thực 2FA cho tài khoản {pendingUser.Email}.", pendingUser.Email, pendingUser.Role);
            ModelState.AddModelError(nameof(model.Code), "Mã xác thực 2FA không hợp lệ hoặc đã hết hạn.");
            PopulateTwoFactorViewBag(pendingUser);
            return View(model);
        }

        HttpContext.Session.Remove(SessionPending2FaUserIdKey);
        await SignInUserAsync(pendingUser);
        await _auditService.LogAsync(HttpContext, "LOGIN_2FA_SUCCESS", "Info",
            $"Xác thực MFA/2FA thành công cho tài khoản {pendingUser.Role}: {pendingUser.Email}.",
            pendingUser.Email, pendingUser.Role);

        TempData["AuthMessage"] = $"Xác thực 2 lớp thành công. Xin chào {pendingUser.FullName} ({pendingUser.Role}).";
        return string.Equals(pendingUser.Role, SecurityRoles.Admin, StringComparison.OrdinalIgnoreCase)
            ? RedirectToAction("Dashboard", "Admin")
            : RedirectToAction("Index", "Home");
    }

    [HttpGet]
    public IActionResult Register()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Home");
        }

        return View(new RegisterViewModel());
    }

    [HttpPost]
    [EnableRateLimiting("auth")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        if (_userRepository.EmailExists(model.Email))
        {
            ModelState.AddModelError(nameof(model.Email), "Email này đã được đăng ký.");
            return View(model);
        }

        // Tài khoản đăng ký mới luôn được gán vai trò tối thiểu là Customer (Least Privilege)
        var user = _userRepository.Create(model.FullName, model.Email, model.Password, SecurityRoles.Customer);
        await SignInUserAsync(user);
        await _auditService.LogAsync(HttpContext, "ACCOUNT_REGISTERED", "Info",
            $"Đăng ký tài khoản khách hàng mới: {user.Email}.", user.Email, user.Role);

        TempData["AuthMessage"] = $"Tạo tài khoản an toàn thành công. Xin chào {user.FullName}.";
        return RedirectToAction("Index", "Home");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        var email = User.FindFirstValue(ClaimTypes.Email) ?? HttpContext.Session.GetString(SessionUserEmailKey);
        var role = User.FindFirstValue(ClaimTypes.Role) ?? HttpContext.Session.GetString(SessionUserRoleKey);

        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        HttpContext.Session.Clear();

        await _auditService.LogAsync(HttpContext, "LOGOUT", "Info",
            "Người dùng đã đăng xuất và hủy phiên làm việc.", email, role);

        TempData["AuthMessage"] = "Bạn đã đăng xuất an toàn.";
        return RedirectToAction("Index", "Home");
    }

    [Authorize]
    [HttpGet]
    public IActionResult Security()
    {
        var user = GetCurrentUser();
        if (user is null)
        {
            return RedirectToAction(nameof(Login));
        }

        var setupSecret = user.TwoFactorSecret;
        if (string.IsNullOrWhiteSpace(setupSecret))
        {
            setupSecret = HttpContext.Session.GetString(SessionSetup2FaSecretKey);
            if (string.IsNullOrWhiteSpace(setupSecret))
            {
                setupSecret = _totpService.GenerateSecretKey();
                HttpContext.Session.SetString(SessionSetup2FaSecretKey, setupSecret);
            }
        }

        var otpUri = _totpService.BuildOtpAuthUri("CafeNang", user.Email, setupSecret);
        ViewBag.User = user;
        ViewBag.DaysSincePasswordChange = (int)(DateTime.UtcNow - user.PasswordChangedAt).TotalDays;
        ViewBag.TwoFactorSetup = new TwoFactorSetupViewModel
        {
            IsEnabled = user.IsTwoFactorEnabled,
            SecretKey = setupSecret,
            QrCodeDataUri = _totpService.GenerateQrCodeDataUri(otpUri),
            CurrentDemoCode = _env.IsDevelopment() ? _totpService.ComputeCode(setupSecret) : null
        };

        return View(new ChangePasswordViewModel());
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        var user = GetCurrentUser();
        if (user is null)
        {
            return RedirectToAction(nameof(Login));
        }

        if (!ModelState.IsValid)
        {
            ViewBag.User = user;
            ViewBag.DaysSincePasswordChange = (int)(DateTime.UtcNow - user.PasswordChangedAt).TotalDays;
            var secret = user.TwoFactorSecret ?? HttpContext.Session.GetString(SessionSetup2FaSecretKey) ?? _totpService.GenerateSecretKey();
            ViewBag.TwoFactorSetup = new TwoFactorSetupViewModel
            {
                IsEnabled = user.IsTwoFactorEnabled,
                SecretKey = secret,
                QrCodeDataUri = _totpService.GenerateQrCodeDataUri(_totpService.BuildOtpAuthUri("CafeNang", user.Email, secret)),
                CurrentDemoCode = _env.IsDevelopment() ? _totpService.ComputeCode(secret) : null
            };
            return View("Security", model);
        }

        var (success, error) = _userRepository.ChangePassword(user.Id, model.CurrentPassword, model.NewPassword);
        if (!success)
        {
            await _auditService.LogAsync(HttpContext, "PASSWORD_CHANGE_FAILED", "Warning",
                $"Đổi mật khẩu thất bại: {error}");
            TempData["SecurityError"] = error;
            return RedirectToAction(nameof(Security));
        }

        await _auditService.LogAsync(HttpContext, "PASSWORD_CHANGED", "Info",
            "Người dùng đã cập nhật mật khẩu mạnh mới (đã lưu lịch sử chống tái sử dụng).");
        TempData["AuthMessage"] = "Đổi mật khẩu thành công!";
        return RedirectToAction(nameof(Security));
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EnableTwoFactor(string verificationCode)
    {
        var user = GetCurrentUser();
        if (user is null)
        {
            return RedirectToAction(nameof(Login));
        }

        var secret = user.TwoFactorSecret ?? HttpContext.Session.GetString(SessionSetup2FaSecretKey);
        if (string.IsNullOrWhiteSpace(secret) || !_totpService.VerifyCode(secret, verificationCode))
        {
            TempData["SecurityError"] = "Mã OTP 6 chữ số không chính xác. Vui lòng thử lại.";
            return RedirectToAction(nameof(Security));
        }

        var backupCodes = _totpService.GenerateBackupCodes();
        _userRepository.EnableTwoFactor(user.Id, secret, backupCodes);
        HttpContext.Session.Remove(SessionSetup2FaSecretKey);

        await _auditService.LogAsync(HttpContext, "MFA_ENABLED", "Info",
            "Người dùng đã kích hoạt xác thực đa nhân tố (TOTP 2FA).");

        TempData["NewBackupCodes"] = string.Join(", ", backupCodes);
        TempData["AuthMessage"] = "Đã kích hoạt xác thực 2 lớp (MFA/2FA) thành công! Hãy lưu lại các mã khôi phục bên dưới.";
        return RedirectToAction(nameof(Security));
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DisableTwoFactor()
    {
        var user = GetCurrentUser();
        if (user is null)
        {
            return RedirectToAction(nameof(Login));
        }

        if (string.Equals(user.Role, SecurityRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            TempData["SecurityError"] = "Chính sách bảo mật bắt buộc tất cả tài khoản Quản trị (Admin) phải duy trì MFA/2FA.";
            return RedirectToAction(nameof(Security));
        }

        _userRepository.DisableTwoFactor(user.Id);
        await _auditService.LogAsync(HttpContext, "MFA_DISABLED", "Warning",
            "Người dùng đã tắt xác thực 2 lớp (MFA/2FA).");

        TempData["AuthMessage"] = "Đã tắt xác thực 2 lớp (MFA/2FA).";
        return RedirectToAction(nameof(Security));
    }

    [HttpGet]
    public async Task<IActionResult> AccessDenied(string? returnUrl = null)
    {
        await _auditService.LogAsync(HttpContext, "ACCESS_DENIED", "Warning",
            $"Từ chối truy cập trái phép vào đường dẫn: {returnUrl ?? Request.Path}");

        Response.StatusCode = StatusCodes.Status403Forbidden;
        ViewBag.ReturnUrl = returnUrl;
        return View();
    }

    private async Task SignInUserAsync(User user)
    {
        // Bảo lưu giỏ hàng trước khi làm mới Session để chống Session Fixation
        var cartSnapshot = HttpContext.Session.GetString("CartItems");
        HttpContext.Session.Clear();
        if (!string.IsNullOrEmpty(cartSnapshot))
        {
            HttpContext.Session.SetString("CartItems", cartSnapshot);
        }

        var normalizedRole = SecurityRoles.Normalize(user.Role);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, normalizedRole)
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            new AuthenticationProperties
            {
                IsPersistent = false,
                IssuedUtc = DateTimeOffset.UtcNow
            });

        HttpContext.Session.SetString(SessionUserNameKey, user.FullName);
        HttpContext.Session.SetString(SessionUserEmailKey, user.Email);
        HttpContext.Session.SetString(SessionUserRoleKey, normalizedRole);
    }

    private User? GetPendingTwoFactorUser()
    {
        var rawId = HttpContext.Session.GetString(SessionPending2FaUserIdKey);
        return Guid.TryParse(rawId, out var id) ? _userRepository.GetById(id) : null;
    }

    private User? GetCurrentUser()
    {
        var rawId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(rawId, out var id) ? _userRepository.GetById(id) : null;
    }

    private void PopulateTwoFactorViewBag(User user)
    {
        ViewBag.PendingEmail = user.Email;
        if (!string.IsNullOrWhiteSpace(user.TwoFactorSecret) && _env.IsDevelopment())
        {
            var otpUri = _totpService.BuildOtpAuthUri("CafeNang", user.Email, user.TwoFactorSecret);
            ViewBag.DemoQrDataUri = _totpService.GenerateQrCodeDataUri(otpUri);
            ViewBag.DemoSecret = user.TwoFactorSecret;
            ViewBag.DemoCurrentCode = _totpService.ComputeCode(user.TwoFactorSecret);
        }
    }
}
