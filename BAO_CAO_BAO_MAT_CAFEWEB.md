# BÁO CÁO ĐỒ ÁN MÔN LẬP TRÌNH WEB AN TOÀN
## NÂNG CẤP VÀ HOÀN THIỆN BẢO MẬT CHO WEBSITE BÁN CÀ PHÊ "CÀ PHÊ NẮNG" (`CafeWeb`)

---

## CHƯƠNG 1. TỔNG QUAN VÀ KIẾN TRÚC HỆ THỐNG WEBSITE BÁN CÀ PHÊ

### 1.1. Giới thiệu bài toán
**Cà Phê Nắng (`CafeWeb`)** là ứng dụng web thương mại điện tử phục vụ chuỗi/quán cà phê đặt hàng trực tuyến với các nghiệp vụ cốt lõi:
- Trưng bày thực đơn đồ uống & bánh ngọt (`Home`, `Products`), kèm trợ lý tư vấn **Nắng AI**.
- Quản lý giỏ hàng theo phiên (`Cart`) và đặt hàng với 2 hình thức thanh toán: **Tiền mặt khi nhận hàng (COD)** và **Cổng thanh toán VNPay** (hỗ trợ cả Sandbox thực tế và Sandbox Mock kèm mã QR).
- Theo dõi lịch sử đơn hàng (`Orders`) và cập nhật trạng thái đơn hàng theo thời gian thực (**SignalR Realtime**: `Đang xử lý` → `Đang pha chế` → `Đang giao` → `Hoàn thành` / `Đã hủy`) kèm khung **Chat trực tuyến** giữa khách hàng và quán.
- Trung tâm quản trị & giám sát bảo mật (**Admin Security Operations Center**) phục vụ quản lý thực đơn, phân quyền người dùng, giám sát nhật ký bảo mật (Audit Logs / SIEM), quản lý Tường lửa Ứng dụng Web (WAF / IP Blacklist) và Sao lưu dữ liệu.

### 1.2. Công nghệ sử dụng (Tech Stack)

| Tầng hệ thống | Công nghệ / Thư viện | Phiên bản | Vai trò |
| :--- | :--- | :---: | :--- |
| **Backend Framework** | ASP.NET Core MVC (C#) | `.NET 10.0` | Xử lý nghiệp vụ MVC, xác thực, phân quyền, middleware bảo mật |
| **Realtime Engine** | ASP.NET Core SignalR | `.NET 10.0` | Đồng bộ trạng thái đơn hàng tức thì, đếm người online, chat trực tuyến |
| **ORM & Database** | Entity Framework Core + SQLite | `10.0.0` | Lưu trữ dữ liệu (`Users`, `PasswordHistories`, `Products`, `Orders`, `OrderItems`, `ChatMessages`, `SecurityAuditLogs`, `BlockedIps`) |
| **Frontend UI** | Razor Views (`.cshtml`), Bootstrap, jQuery, SignalR JS | Bootstrap `5.3.3`, jQuery `3.7.1` | Giao diện web responsive, validation phía client và tương tác realtime |
| **Thanh toán & Mã hóa** | `VnPayService` (HMAC-SHA512), `QRCoder`, `PBKDF2-HMAC-SHA512`, `TOTP RFC 6238` | `QRCoder 1.9.0` | Thanh toán điện tử có chữ ký toàn vẹn, sinh mã QR 2FA & VNPAY-QR |
| **Hạ tầng triển khai** | Nginx Reverse Proxy + Let's Encrypt Certbot + Kestrel | TLS 1.2 / 1.3 | Chấm dứt SSL/TLS, chuyển hướng HTTP → HTTPS, giới hạn tần suất tầng Proxy |

### 1.3. Kiến trúc đường ống bảo mật (Security Request Pipeline)

```mermaid
flowchart TD
    A["Trình duyệt Khách hàng / Attacker"] -->|"HTTPS (TLS 1.2/1.3) + HSTS"| B["CDN / Anti-DDoS & Nginx Reverse Proxy<br/>(HTTP→HTTPS 301, Rate Limit, Proxy Headers)"]
    B --> C["1. SecurityHeadersMiddleware<br/>(CSP strict, X-Frame-Options, nosniff, HSTS)"]
    C --> D["2. WafMiddleware + IpBlacklistService<br/>(Chặn IP Blacklist, lọc SQLi/XSS/Path Traversal/CmdI)"]
    D -->|"Vi phạm -> HTTP 403 + Auto-Ban"| L["SecurityAuditService<br/>(SQLite + logs/security-YYYYMMDD.jsonl)"]
    D -->|"Hợp lệ"| E["3. Routing & ASP.NET Core Rate Limiter<br/>(Global 100 req/m · Auth 8 req/m -> HTTP 429)"]
    E --> F["4. Session & Cookie Authentication<br/>(HttpOnly, SameSite, Secure, Anti-Session Fixation)"]
    F --> G["5. RBAC Authorization Policies<br/>(Customer / Staff / Admin + Mandatory 2FA)"]
    G --> H["Controllers / SignalR Hub<br/>(Global AntiForgery CSRF, Input Validation, Chống IDOR)"]
    H --> I["SQLite Database (cafeweb.db)<br/>+ Online Backup & SHA-256 Checksum"]
```

### 1.4. Tài khoản thử nghiệm theo mô hình phân quyền 3 vai trò (RBAC)

| Vai trò (Role) | Email đăng nhập | Mật khẩu mạnh mẫu | Yêu cầu MFA/2FA | Phạm vi quyền hạn (Least Privilege) |
| :--- | :--- | :--- | :---: | :--- |
| **Admin** (Quản trị viên) | `admin@cafenang.vn` | `Admin@CafeNang2026!` | **Bắt buộc (TOTP 2FA)** | Toàn quyền quản trị: Thực đơn (CRUD), Người dùng & RBAC, Nhật ký Audit/SIEM, WAF & IP Blacklist, Sao lưu DB, Bảng pha chế |
| **Staff** (Nhân viên / Barista) | `staff@cafenang.vn` | `Staff@CafeNang2026!` | Tùy chọn | Truy cập **Bảng pha chế** (`/Orders/Manage`), cập nhật trạng thái đơn hàng, chat tư cách Nhân viên. **Bị chặn 403** khỏi `/Admin/*` |
| **Customer** (Khách hàng) | `demo@cafenang.vn` | `Customer@Nang2026!` | Tùy chọn | Xem thực đơn, đặt hàng, chỉ xem đơn hàng của chính mình. **Bị chặn 403** khỏi `/Orders/Manage` và `/Admin/*` |

---

## CHƯƠNG 2. ĐÁNH GIÁ HIỆN TRẠNG BẢO MẬT TRƯỚC KHI NÂNG CẤP

Qua quá trình kiểm toán toàn bộ mã nguồn ban đầu của dự án `CafeWeb`, phát hiện **12 lỗ hổng và điểm yếu bảo mật nghiêm trọng** đối chiếu theo chuẩn **OWASP Top 10 (2021)**:

| STT | Mức độ | Tên lỗ hổng / Điểm yếu | Nhóm OWASP | Vị trí trong mã nguồn cũ | Mô tả rủi ro thực tế |
| :-: | :---: | :--- | :--- | :--- | :--- |
| 1 | **CRITICAL** | Lưu & so sánh mật khẩu dạng văn bản thuần (Plaintext) | A02:2021 Cryptographic Failures | `Models/UserRepository.cs` (L29, L42), `Data/DbInitializer.cs` (L21, L32) | Mật khẩu `123456`, `admin123` lưu thô không băm; so sánh `u.Password == password` dễ bị Timing Attack và lộ toàn bộ tài khoản nếu rò rỉ file `cafeweb.db`. |
| 2 | **CRITICAL** | Lộ khóa bí mật & tệp nhạy cảm trong mã nguồn | A05:2021 Security Misconfiguration | `appsettings.json` (L12-13, L22), `Services/VnPayService.cs` (L13), `.aspnet/DataProtection-Keys/*.xml` | Hardcode `VnPay:HashSecret` và `MockHashSecret`, đưa cả khóa DataProtection và file `cafeweb.db` lên repo; mở rộng `"AllowedHosts": "*"`. |
| 3 | **HIGH** | Lỗ hổng DOM-based & Stored XSS tại AI Chat Box | A03:2021 Injection | `Views/Home/Index.cshtml` (L109-161) | Dùng `chatBody.insertAdjacentHTML('beforeend', ... ${message} ...)` và `${aiReply}` không escape -> nhập `<img src=x onerror=alert(1)>` sẽ thực thi JS ngay lập tức. |
| 4 | **HIGH** | Thiếu phân quyền RBAC chi tiết & Session Fixation | A01:2021 Broken Access Control | `AccountController.cs` (L45-47), `OrdersController.cs` (L59-85), `Program.cs` | Chỉ có 2 role (`Customer`, `Admin`), chưa tách vai trò `Staff/Barista`; tự kiểm tra session thủ công thay vì Cookie Auth + Claims/`[Authorize]`; không làm mới Session sau đăng nhập. |
| 5 | **HIGH** | Lỗ hổng IDOR trên SignalR Hub & VNPay Return | A01:2021 Broken Access Control | `Hubs/CafeRealtimeHub.cs` (L63-64), `Controllers/CartController.cs` (L258-275) | `JoinOrderRoom(orderId)` không kiểm tra chủ đơn; `VnPayReturn` hiển thị toàn bộ thông tin đơn hàng (Tên, SĐT, Địa chỉ) kể cả khi chữ ký sai và không kiểm tra `vnp_Amount == order.Total`. |
| 6 | **HIGH** | Thiếu bảo vệ tài khoản Quản trị (Mật khẩu yếu, không 2FA, không Lockout) | A07:2021 Auth Failures | `Models/AccountViewModels.cs` (L30), `Controllers/AccountController.cs` | Chỉ yêu cầu mật khẩu ≥ 6 ký tự; không có giới hạn số lần đăng nhập sai (Brute-force); không có MFA/2FA cho Admin; không chống tái sử dụng mật khẩu. |
| 7 | **HIGH** | Thiếu WAF, Rate Limiting & Chặn IP đáng ngờ | A04/A05:2021 | `Program.cs`, `Hubs/CafeRealtimeHub.cs` (L77-125) | Không lọc payload tấn công SQLi/XSS/Path Traversal; không giới hạn tốc độ truy cập chống Brute-force/HTTP Flood; khách ẩn danh có thể spam chat ghi thẳng vào DB. |
| 8 | **HIGH** | Lỗi nghiệp vụ giỏ hàng (Số lượng âm & tin cậy giá Session) | A04:2021 Insecure Design | `Controllers/CartController.cs` (L41-52), `Services/CartService.cs` | Không kiểm tra `quantity > 0` phía server -> có thể truyền `quantity = -5` để làm âm/giảm tổng tiền thanh toán. |
| 9 | **MEDIUM** | Thiếu HTTP Security Headers & cấu hình HTTPS chưa chặt | A05:2021 Security Misconfiguration | `Program.cs` (L36-45), `Views/Home/Index.cshtml` | Thiếu CSP, `X-Frame-Options`, `X-Content-Type-Options`, `Referrer-Policy`, `Permissions-Policy`; HSTS chưa cấu hình `max-age`/`preload`; nhiều inline script/onclick cản trở CSP. |
| 10 | **MEDIUM** | Thiếu Giám sát & Ghi log bảo mật (Audit Logging) | A09:2021 Logging Failures | Toàn bộ ứng dụng | Không ghi nhận đăng nhập thất bại, vi phạm phân quyền, hành vi tấn công WAF hay thay đổi đơn hàng/sản phẩm/vai trò. |
| 11 | **MEDIUM** | Thiếu Kế hoạch & Script Sao lưu – Phục hồi dữ liệu | A05/Availability | Không tồn tại | Không có cơ chế backup SQLite an toàn khi ứng dụng đang chạy, không có kiểm tra toàn vẹn (SHA-256) và kịch bản khôi phục sự cố. |
| 12 | **LOW** | Tệp rác & quản lý Dependencies lỏng lẻo | A06:2021 Vulnerable Components | `Controllers/Login.cshtml`, `Register.cshtml`, `run.*.log`, `cafeweb.zip` | Tồn tại 2 file 0 byte sai vị trí, file log/zip thừa và thiếu `.gitignore` chuẩn bảo vệ bí mật. |

---

## CHƯƠNG 3. BẢNG ĐỐI CHIẾU TRƯỚC – SAU VÀ CHI TIẾT NÂNG CẤP BẢO MẬT

### 3.1. Bảng tổng hợp đối chiếu Trước và Sau nâng cấp

| Tiêu chí bảo mật | Trước khi nâng cấp | Sau khi nâng cấp | Tệp mã nguồn đã triển khai |
| :--- | :--- | :--- | :--- |
| **1. Phân quyền RBAC & Least Privilege** | Chỉ có 2 role (`Customer`, `Admin`); kiểm tra chuỗi session thủ công; lỗi IDOR ở SignalR & VNPayReturn | 3 vai trò rõ ràng (`Customer`, `Staff`, `Admin`) dùng **Cookie Auth + Claims + `[Authorize(Policy=...)]`**; phân tách UI theo vai trò; chặn triệt để IDOR | `Security/SecurityRoles.cs`, `Program.cs`, `AdminController.cs`, `OrdersController.cs`, `CartController.cs`, `CafeRealtimeHub.cs`, `_Layout.cshtml` |
| **2. Bảo vệ Tài khoản Quản trị** | Mật khẩu ≥ 6 ký tự lưu plaintext (`admin123`); không Lockout; không 2FA | Bắt buộc mật khẩu **> 12 ký tự** (hoa/thường/số/đặc biệt); băm **PBKDF2-HMAC-SHA512 (600.000 vòng, salt 128-bit)**; chống tái sử dụng 5 mật khẩu & cảnh báo 90 ngày; khóa 15 phút sau 5 lần sai; **TOTP MFA/2FA chuẩn RFC 6238** kèm QR Code & Backup Codes | `PasswordSecurityService.cs`, `StrongPasswordAttribute.cs`, `TotpService.cs`, `UserRepository.cs`, `AccountController.cs`, `VerifyTwoFactor.cshtml`, `Security.cshtml` |
| **3. WAF, Rate Limiting & Chống tấn công cơ bản** | Không có WAF; không có Rate Limit; lỗi DOM/Stored XSS tại AI Chat; lỗi số lượng giỏ hàng âm | `WafMiddleware` chặn **SQLi, XSS, Path Traversal, CmdI** (HTTP 403) + **Auto-Ban IP** sau 5 vi phạm; **Rate Limiter** (Global 100/m, Auth 8/m → HTTP 429); sửa triệt để XSS bằng `textContent`; bật Anti-CSRF toàn cục; đối chiếu giá DB & chặn `quantity` ngoài `[1..50]` | `Middleware/WafMiddleware.cs`, `Services/IpBlacklistService.cs`, `Program.cs`, `wwwroot/js/ai-chat.js`, `CartController.cs`, `CartService.cs` |
| **4. Mã hóa dữ liệu, HTTPS & Security Headers** | Thiếu CSP/X-Frame/nosniff; hardcode `VnPay:HashSecret`; lộ header `Server`; inline JS vi phạm CSP | `SecurityHeadersMiddleware` đầy đủ **HSTS preload, CSP `script-src 'self'` + `upgrade-insecure-requests`, X-Frame-Options: DENY, nosniff**; tắt header `Server`; tách toàn bộ inline JS; gỡ hardcoded secrets; kèm cấu hình **Nginx HTTPS + Certbot Let's Encrypt** | `Middleware/SecurityHeadersMiddleware.cs`, `Program.cs`, `appsettings.json`, `deploy/nginx-cafeweb.conf`, `deploy/setup-https-letsencrypt.sh` |
| **5. Giám sát & Ghi log (Audit / SIEM)** | Không có log bảo mật | Bảng `SecurityAuditLogs` + ghi song song ra `logs/security-YYYYMMDD.jsonl` (SIEM-ready); giao diện lọc & xuất JSON cho Admin | `Services/SecurityAuditService.cs`, `Models/SecurityAuditLog.cs`, `AdminController.cs`, `Views/Admin/AuditLogs.cshtml` |
| **6. Sao lưu & Phục hồi dữ liệu** | Không có script hoặc công cụ backup | **SQLite Online Backup API** tích hợp trong Admin (`/Admin/Backup`) + script PowerShell (`backup-db.ps1`, `restore-db.ps1`) & Bash (`backup-db.sh`, `restore-db.sh`) kèm **SHA-256**, `PRAGMA integrity_check`, chiến lược 3-2-1 | `Services/DatabaseBackupService.cs`, `scripts/backup-db.ps1`, `scripts/restore-db.ps1`, `scripts/backup-db.sh`, `scripts/restore-db.sh`, `Views/Admin/Backup.cshtml` |
| **7. Cập nhật Dependencies & Dọn dẹp dự án** | Còn file rác 0 byte, lộ `.aspnet/DataProtection-Keys`, thiếu `.gitignore` | Rà soát `CafeWeb.csproj` (`.NET 10.0`, `EF Core 10.0.0`, `QRCoder 1.9.0`), `wwwroot/lib` (`jQuery 3.7.1`, `Bootstrap 5.3.3`); xóa file rác & khóa lộ; bổ sung `.gitignore` chuẩn | `CafeWeb.csproj`, `.gitignore`, `appsettings.Example.json` |

---

### 3.2. Chi tiết kỹ thuật & trích dẫn mã nguồn thực tế

#### (1) Quản lý & Phân quyền Người dùng An toàn (RBAC & Least Privilege)

- **Trước khi sửa (`Controllers/OrdersController.cs` & `Hubs/CafeRealtimeHub.cs`):**
  ```csharp
  // Chỉ kiểm tra Session thủ công, không phân tách Staff và Admin
  private bool IsAdmin() =>
      string.Equals(HttpContext.Session.GetString("Auth.UserRole"), "Admin", StringComparison.OrdinalIgnoreCase);

  // Lỗ hổng IDOR trong SignalR: bất kỳ ai cũng có thể tham gia phòng theo dõi đơn hàng bất kỳ
  public Task JoinOrderRoom(int orderId) =>
      Groups.AddToGroupAsync(Context.ConnectionId, OrderGroup(orderId));
  ```

- **Sau khi sửa (`Program.cs`, `Controllers/AdminController.cs`, `Controllers/OrdersController.cs`, `Hubs/CafeRealtimeHub.cs`):**
  ```csharp
  // Program.cs: Chuẩn hóa Cookie Auth + Claims + Authorization Policies
  builder.Services.AddAuthorization(options =>
  {
      options.AddPolicy(SecurityRoles.Policies.RequireAdmin, policy =>
          policy.RequireAuthenticatedUser().RequireRole(SecurityRoles.Admin));

      options.AddPolicy(SecurityRoles.Policies.RequireStaffOrAdmin, policy =>
          policy.RequireAuthenticatedUser().RequireRole(SecurityRoles.Staff, SecurityRoles.Admin));
  });

  // AdminController.cs: Chỉ Admin được quản trị sản phẩm, người dùng, audit log, WAF, backup
  [Authorize(Policy = SecurityRoles.Policies.RequireAdmin)]
  public class AdminController : Controller { ... }

  // OrdersController.cs: Staff (Barista) và Admin được vận hành Bảng pha chế
  [Authorize(Policy = SecurityRoles.Policies.RequireStaffOrAdmin)]
  [HttpGet]
  public IActionResult Manage() { ... }

  // CafeRealtimeHub.cs: Chặn IDOR bằng cách kiểm tra chủ sở hữu đơn hàng trước khi cho vào room
  if (!isPrivileged)
  {
      var ownsOrder = await _db.Orders.AsNoTracking().AnyAsync(o =>
          o.OrderId == orderId && o.UserEmail != null && o.UserEmail.ToLower() == normalized);
      if (!ownsOrder)
      {
          await _auditService.LogAsync(Context.GetHttpContext(), "SIGNALR_IDOR_BLOCKED", "Warning", ...);
          return;
      }
  }
  ```
- **Cơ chế hoạt động:** Khi đăng nhập thành công, hệ thống xóa/làm mới Session (chống Session Fixation) và phát hành Cookie xác thực được mã hóa bởi Data Protection chứa `ClaimsPrincipal` (`NameIdentifier`, `Name`, `Email`, `Role`). Mọi request tới endpoint nhạy cảm đều đi qua middleware `UseAuthentication` → `UseAuthorization` để đối chiếu Policy ở tầng backend, đồng thời `_Layout.cshtml` chỉ hiển thị menu đúng vai trò trên frontend.

---

#### (2) Bảo vệ Tài khoản Quản trị (PBKDF2-HMAC-SHA512, Chính sách mật khẩu mạnh & MFA/2FA)

- **Trước khi sửa (`Models/UserRepository.cs`):**
  ```csharp
  // Lưu và so sánh mật khẩu dạng văn bản thuần (Plaintext)
  public User Create(string fullName, string email, string password)
  {
      var user = new User { FullName = fullName.Trim(), Email = email.Trim(), Password = password };
      ...
  }
  public User? ValidateCredentials(string email, string password) =>
      _db.Users.AsNoTracking().FirstOrDefault(u => u.Email.ToLower() == normalized && u.Password == password);
  ```

- **Sau khi sửa (`Services/PasswordSecurityService.cs` & `Services/TotpService.cs`):**
  ```csharp
  // PasswordSecurityService.cs: Băm PBKDF2-HMAC-SHA512 chuẩn OWASP (600.000 vòng, salt 128-bit)
  public static string HashPassword(string plainPassword)
  {
      var salt = RandomNumberGenerator.GetBytes(16);
      var hash = Rfc2898DeriveBytes.Pbkdf2(
          Encoding.UTF8.GetBytes(plainPassword), salt, 600_000, HashAlgorithmName.SHA512, 32);
      return $"PBKDF2-SHA512$600000${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
  }

  // So sánh bằng CryptographicOperations.FixedTimeEquals để chống Timing Attack
  return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
  ```
  ```csharp
  // AccountController.cs: Tài khoản Admin bắt buộc chuyển sang bước xác thực TOTP 2FA trước khi cấp Cookie
  var requires2Fa = user.IsTwoFactorEnabled ||
                    string.Equals(user.Role, SecurityRoles.Admin, StringComparison.OrdinalIgnoreCase);
  if (requires2Fa && !string.IsNullOrWhiteSpace(user.TwoFactorSecret))
  {
      HttpContext.Session.SetString(SessionPending2FaUserIdKey, user.Id.ToString());
      return RedirectToAction(nameof(VerifyTwoFactor));
  }
  ```
- **Cơ chế hoạt động:**
  1. Mật khẩu được kiểm tra bởi `StrongPasswordAttribute` (bắt buộc > 12 ký tự, gồm chữ hoa, chữ thường, số, ký tự đặc biệt, không nằm trong danh sách mật khẩu phổ biến).
  2. Khi lưu DB, mật khẩu được trộn với `salt` ngẫu nhiên 128-bit và chạy 600.000 vòng PBKDF2-HMAC-SHA512, giúp vô hiệu hóa hoàn toàn Rainbow Table và làm chậm tấn công dò mật khẩu offline.
  3. Bảng `PasswordHistories` chặn tái sử dụng 5 mật khẩu gần nhất; thuộc tính `PasswordChangedAt` theo dõi chu kỳ đổi mật khẩu 90 ngày.
  4. Nhập sai 5 lần liên tiếp sẽ kích hoạt **Account Lockout** trong 15 phút.
  5. Tài khoản `Admin` bắt buộc qua bước `VerifyTwoFactor` sử dụng chuẩn **TOTP RFC 6238** (6 chữ số thay đổi mỗi 30 giây, sinh QR Code bằng `QRCoder` cho Google/Microsoft Authenticator và hỗ trợ 6 mã khôi phục dự phòng đã băm SHA-256).

---

#### (3) Tường lửa Ứng dụng Web (WAF), Rate Limiting & Chống XSS/CSRF/Input Tampering

- **Trước khi sửa (`Views/Home/Index.cshtml` dòng 148-151):**
  ```javascript
  // LỖ HỔNG DOM-BASED & STORED XSS
  chatBody.insertAdjacentHTML('beforeend', `
      <div class="d-flex flex-row justify-content-end mb-3">
          <div class="p-3 border bg-warning rounded-4 shadow-sm text-dark"><p class="small mb-0 fw-medium">${message}</p></div>
      </div>`);
  ```

- **Sau khi sửa (`wwwroot/js/ai-chat.js`, `Middleware/WafMiddleware.cs`, `Program.cs`):**
  ```javascript
  // ai-chat.js: Xây dựng DOM thuần bằng createTextNode & textContent -> chặn triệt để XSS
  parts.forEach((part) => {
      if (typeof part === 'string') {
          p.appendChild(document.createTextNode(part));
      } else if (part && part.strong) {
          const strongEl = document.createElement('strong');
          strongEl.textContent = part.strong;
          p.appendChild(strongEl);
      }
  });
  ```
  ```csharp
  // WafMiddleware.cs: Lọc SQLi, XSS, Path Traversal, Command Injection & Auto-Ban IP
  var activeBlock = await blacklistService.GetActiveBlockAsync(clientIp);
  if (activeBlock is not null) { /* Trả HTTP 403 Forbidden */ }

  var matchedRule = MatchRule(rawTarget) ?? MatchRule(userAgent) ?? await InspectBodyAsync(context);
  if (matchedRule is not null)
  {
      await auditService.LogAsync(context, $"WAF_{matchedRule}", "Critical", ...);
      await blacklistService.RecordViolationAsync(clientIp, matchedRule, context);
      await WriteBlockedResponseAsync(context, ..., matchedRule); // HTTP 403
      return;
  }
  ```
  ```csharp
  // Program.cs: Rate Limiter chống Brute-force & HTTP Flood + Chống CSRF toàn cục
  builder.Services.AddControllersWithViews(options =>
      options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

  builder.Services.AddRateLimiter(options => {
      options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
      // Global: 100 req/phút/IP | Auth (/Account/Login, Register, 2FA): 8 req/phút/IP
  });
  ```
- **Cơ chế hoạt động:** Mọi request đi qua `WafMiddleware` để đối chiếu danh sách IP bị chặn và bộ quy tắc regex phát hiện SQLi/XSS/Path Traversal/Command Injection trên URL, Header và Form/JSON body. Nếu một IP vi phạm từ 5 lần trở lên trong 5 phút, `IpBlacklistService` sẽ tự động khóa IP đó 30 phút (Auto-Ban). Tiếp đó `UseRateLimiter()` giới hạn 100 req/phút toàn cục và 8 req/phút cho các endpoint xác thực (trả về `HTTP 429`). Ngoài ra `CartController` kiểm tra chặt `1 <= quantity <= 50` và tính lại đơn giá từ DB khi Checkout, đồng thời `VnPayReturn` xác thực chữ ký HMAC-SHA512 + đối khớp `vnp_Amount` trước khi trả kết quả.

---

#### (4) Mã hóa Dữ liệu, HTTPS & HTTP Security Headers (kèm Triển khai Let's Encrypt & Nginx)

- **Code `Middleware/SecurityHeadersMiddleware.cs`:**
  ```csharp
  headers["X-Content-Type-Options"] = "nosniff";
  headers["X-Frame-Options"] = "DENY";
  headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
  headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
  headers["Content-Security-Policy"] =
      "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
      "img-src 'self' https://images.unsplash.com data:; connect-src 'self' ws: wss:; " +
      "object-src 'none'; base-uri 'self'; form-action 'self' https://sandbox.vnpayment.vn; " +
      "frame-ancestors 'none'; upgrade-insecure-requests";
  if (context.Request.IsHttps)
      headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains; preload";
  headers.Remove("Server");
  headers.Remove("X-Powered-By");
  ```
- **Chống Mixed Content & Loại bỏ inline script:** Toàn bộ `<script>` nội tuyến và `onclick="..."` trong `Home/Index.cshtml`, `Cart/Checkout.cshtml`, `Cart/Confirmation.cshtml` đã được tách ra `wwwroot/js/ai-chat.js`, `checkout.js`, `order-poll.js` để chính sách `script-src 'self'` hoạt động nghiêm ngặt mà không cần `'unsafe-inline'`. Mọi URL ảnh sản phẩm đều được `ProductViewModel.IsSafeImageUrl` kiểm tra bắt buộc dùng `https://` hoặc đường dẫn nội bộ `/`, kết hợp chỉ thị CSP `upgrade-insecure-requests`.
- **Triển khai HTTPS máy chủ Web với Let's Encrypt & Nginx (đáp ứng yêu cầu Bài tập 2.1):**
  - File cấu hình Virtual Host HTTPS: [`deploy/nginx-cafeweb.conf`](file:///d:/PMWebantoan/webNC-main/deploy/nginx-cafeweb.conf) (chuyển hướng HTTP 80 → HTTPS 443 bằng `301`, cấu hình `TLSv1.2 TLSv1.3`, OCSP Stapling, HSTS preload, proxy WebSocket cho `/hubs/cafe` và `limit_req_zone` chống Brute-force).
  - Kịch bản Bash tự động hóa cài đặt & cấp chứng chỉ SSL: [`deploy/setup-https-letsencrypt.sh`](file:///d:/PMWebantoan/webNC-main/deploy/setup-https-letsencrypt.sh).
  - Các lệnh kiểm tra vận hành chuẩn khi triển khai trên VPS Linux:
    ```bash
    # 1. Chạy script tự động cài đặt Nginx + Let's Encrypt
    sudo chmod +x deploy/setup-https-letsencrypt.sh
    sudo ./deploy/setup-https-letsencrypt.sh cafenang.vn admin@cafenang.vn

    # 2. Kiểm tra chuyển hướng HTTP -> HTTPS và Security Headers
    curl -I http://cafenang.vn
    curl -I https://cafenang.vn

    # 3. Kiểm tra chuỗi chứng chỉ SSL/TLS bằng OpenSSL
    echo | openssl s_client -connect cafenang.vn:443 -servername cafenang.vn 2>/dev/null \
        | openssl x509 -noout -issuer -subject -dates

    # 4. Kiểm thử cơ chế tự động gia hạn chứng chỉ trước khi hết hạn 90 ngày
    sudo certbot renew --dry-run
    ```

---

#### (5) Giám sát & Ghi log Hệ thống (Security Audit Logging)

- **Code `Services/SecurityAuditService.cs`:** Ghi đồng thời mọi sự kiện quan trọng (`LOGIN_SUCCESS`, `LOGIN_FAILED`, `LOGIN_LOCKED_OUT`, `LOGIN_2FA_SUCCESS`, `LOGIN_2FA_FAILED`, `ACCESS_DENIED`, `WAF_SQL_INJECTION`, `WAF_XSS_ATTACK`, `RATE_LIMIT_EXCEEDED`, `IP_BLOCKED`, `ORDER_STATUS_UPDATED`, `PRODUCT_CREATED/DELETED`, `USER_ROLE_CHANGED`, `DATABASE_BACKUP_CREATED`) vào:
  1. Bảng `SecurityAuditLogs` trong SQLite (xem & lọc trực tiếp tại `/Admin/AuditLogs`).
  2. Tệp JSON Lines theo ngày `logs/security-YYYYMMDD.jsonl` theo định dạng có cấu trúc chuẩn, sẵn sàng cho **Filebeat / Wazuh Agent / Splunk Forwarder** thu thập về hệ thống **SIEM** tập trung.

---

#### (6) Kế hoạch Sao lưu và Phục hồi Dữ liệu (Backup & Recovery)

- **Sao lưu trực tuyến trong ứng dụng (`Services/DatabaseBackupService.cs`):** Dùng `SqliteConnection.BackupDatabase(destination)` (SQLite Online Backup API — đảm bảo an toàn tuyệt đối ngay cả khi DB đang hoạt động ở chế độ WAL), chạy kiểm tra toàn vẹn `PRAGMA integrity_check;`, nén `.zip` kèm timestamp UTC (`cafeweb_backup_YYYYMMDD_HHmmss.zip`) và sinh tệp chữ ký `SHA-256` (`.sha256`).
- **Kịch bản tự động hóa định kỳ:**
  - Windows Task Scheduler: [`scripts/backup-db.ps1`](file:///d:/PMWebantoan/webNC-main/scripts/backup-db.ps1) & [`scripts/restore-db.ps1`](file:///d:/PMWebantoan/webNC-main/scripts/restore-db.ps1) (hỗ trợ tham số `-OffsiteDir` đồng bộ bản sao thứ 2 và `-RetentionDays` xoay vòng xóa bản cũ).
  - Linux Cron (`0 2 * * *`): [`scripts/backup-db.sh`](file:///d:/PMWebantoan/webNC-main/scripts/backup-db.sh) & [`scripts/restore-db.sh`](file:///d:/PMWebantoan/webNC-main/scripts/restore-db.sh).
- **Chiến lược lưu trữ 3-2-1 cho Cà Phê Nắng:**
  - **3 bản sao dữ liệu:** 1 bản chạy chính (`cafeweb.db`) + 2 bản sao lưu.
  - **2 loại phương tiện lưu trữ khác nhau:** Đĩa cục bộ máy chủ (`backups/`) + Lưu trữ đám mây mã hóa (Google Drive / AWS S3 / Azure Blob).
  - **1 bản ngoại tuyến (Offline/Air-gapped):** Sao chép định kỳ hàng tuần ra ổ cứng rời ngắt kết nối mạng để chống Ransomware mã hóa toàn bộ hệ thống.
  - **Lịch sao lưu & diễn tập phục hồi:** Hàng ngày (02:00 AM, giữ 14 ngày), Hàng tuần (Chủ nhật, giữ 8 tuần), Hàng tháng (ngày 1, giữ 12 tháng); định kỳ mỗi tháng thực hiện kiểm thử phục hồi (`VerifyBackup` / `restore-db.ps1`) để xác nhận toàn vẹn SHA-256 và `PRAGMA integrity_check = ok`.

---

#### (7) Cập nhật Ứng dụng, Dependencies & Vệ sinh Mã nguồn

- **Rà soát gói phụ thuộc hiện tại (`CafeWeb.csproj` & `wwwroot/lib`):**
  - `.NET TargetFramework`: `net10.0` (phiên bản LTS mới nhất).
  - `Microsoft.EntityFrameworkCore.Sqlite`: `10.0.0` (không có phụ thuộc dư thừa).
  - `QRCoder`: `1.9.0` (dùng trực tiếp cho cả VNPAY-QR và TOTP 2FA QR).
  - Frontend: `jQuery 3.7.1`, `Bootstrap 5.3.3` (không chứa lỗ hổng XSS cũ của jQuery < 3.5.0).
  - **Không cài thêm thư viện bên ngoài không cần thiết** (tận dụng mật mã PBKDF2-HMAC-SHA512, HMAC-SHA1 TOTP và Rate Limiting tích hợp sẵn của .NET 10 để thu hẹp bề mặt tấn công chuỗi cung ứng).
- **Dọn dẹp tệp rác & bí mật lộ:** Đã xóa `Controllers/Login.cshtml` (0 byte), `Controllers/Register.cshtml` (0 byte), `run.out.log`, `run.err.log`, `.DS_Store`, thư mục `.aspnet/DataProtection-Keys/` bị lộ; gỡ bỏ `VnPay:HashSecret` khỏi `appsettings.json`; tạo `.gitignore` chuẩn và `appsettings.Example.json`.
- **Quy trình kiểm tra cập nhật định kỳ (hàng tuần/tháng):**
  ```bash
  dotnet list CafeWeb.csproj package --vulnerable --include-transitive
  dotnet list CafeWeb.csproj package --outdated
  ```

---

## CHƯƠNG 4. KẾT QUẢ KIỂM THỬ BẢO MẬT THỰC TẾ

Toàn bộ các cơ chế bảo mật đã được biên dịch (`dotnet build`: **0 Errors**) và kiểm thử tự động trực tiếp trên máy chủ cục bộ (`http://127.0.0.1:5199`):

| Hạng mục kiểm thử | Kịch bản kiểm thử thực tế | Kết quả thu được | Đánh giá |
| :--- | :--- | :--- | :---: |
| **HTTP Security Headers** | `GET /` kiểm tra header phản hồi | Có đủ `Content-Security-Policy` (`script-src 'self'`, `upgrade-insecure-requests`, `frame-ancestors 'none'`), `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff`, `Referrer-Policy`, `Permissions-Policy`; header `Server` đã bị ẩn (`<ABSENT>`). | **ĐẠT** |
| **Chính sách mật khẩu mạnh** | `POST /Account/Register` với mật khẩu yếu `123456` | Bị từ chối ngay ở tầng validation (`Weak password '123456' rejected: True`). | **ĐẠT** |
| **Phân quyền RBAC — Customer** | Đăng nhập `demo@cafenang.vn` và truy cập `/Orders/Manage`, `/Admin/Dashboard` | Cả 2 đường dẫn đều bị chặn với **HTTP 403 Forbidden** và ghi log `ACCESS_DENIED`. | **ĐẠT** |
| **Phân quyền RBAC — Staff** | Đăng nhập `staff@cafenang.vn` và truy cập `/Orders/Manage`, `/Admin/Dashboard` | `/Orders/Manage` trả **HTTP 200 OK** (được phép pha chế); `/Admin/Dashboard` bị chặn **HTTP 403 Forbidden** (đúng nguyên tắc Least Privilege). | **ĐẠT** |
| **Admin MFA / 2FA (TOTP)** | Đăng nhập `admin@cafenang.vn` với mật khẩu mạnh `Admin@CafeNang2026!` | Tự động chuyển sang `/Account/VerifyTwoFactor`, xác thực thành công mã TOTP 6 chữ số (vd: `873849`) rồi mới cấp quyền vào `/Admin/Dashboard`. | **ĐẠT** |
| **WAF chống SQL Injection** | `GET /Products?q=1' OR '1'='1` | Bị chặn ngay với **HTTP 403**: `{"error":"WAF_BLOCKED","rule":"SQL_INJECTION",...}` và ghi log mức `Critical`. | **ĐẠT** |
| **WAF chống XSS** | `GET /Products?q=<script>alert(1)</script>` | Bị chặn ngay với **HTTP 403**: `{"error":"WAF_BLOCKED","rule":"XSS_ATTACK",...}` và ghi log mức `Critical`. | **ĐẠT** |
| **WAF chống Path Traversal** | `GET /Products?file=../../etc/passwd` | Bị chặn ngay với **HTTP 403**: `{"error":"WAF_BLOCKED","rule":"PATH_TRAVERSAL",...}` và ghi log mức `Critical`. | **ĐẠT** |
| **Chặn số lượng giỏ hàng âm** | `POST /Cart/Add` với `quantity=-5` | Bị từ chối, chuyển hướng kèm cảnh báo lỗi và ghi log `CART_INVALID_QUANTITY`. | **ĐẠT** |
| **Rate Limiting chống Brute-force** | Gửi liên tiếp các request `POST /Account/Login` sai mật khẩu | Kích hoạt giới hạn tần suất và trả về **HTTP 429 Too Many Requests**, đồng thời ghi log `RATE_LIMIT_EXCEEDED`. | **ĐẠT** |
| **Audit Logging (SIEM JSONL)** | Kiểm tra thư mục `logs/` sau phiên kiểm thử | Tạo tệp `logs/security-20261209.jsonl` với 33 bản ghi JSON có cấu trúc đầy đủ (`timestamp`, `eventType`, `severity`, `userEmail`, `ipAddress`, `path`, `details`). | **ĐẠT** |
| **Sao lưu & Phục hồi DB** | Chạy `Admin -> CreateBackup`, `scripts/backup-db.ps1` và `scripts/restore-db.ps1` | Tạo thành công `cafeweb_backup_20261209_070644.zip` kèm mã SHA-256 (`10a73118...`), đồng bộ bản offsite và kiểm thử phục hồi khớp SHA-256 100%. | **ĐẠT** |

---

## CHƯƠNG 5. CHÍNH SÁCH BẢO MẬT, PHÒNG CHỐNG DDOS VÀ GIÁM SÁT – CẢI TIẾN LIÊN TỤC

*(Phần đề xuất áp dụng cụ thể cho mô hình vận hành thực tế của chuỗi/quán **Cà Phê Nắng** nhằm hoàn thiện đầy đủ khía cạnh quản trị và lý thuyết cho báo cáo.)*

### 5.1. Thiết lập Chính sách Bảo mật và Nâng cao Nhận thức

#### a. Ban hành Chính sách Bảo mật Thông tin cho Cà Phê Nắng
1. **Chính sách Tài khoản & Xác thực:**
   - Mỗi nhân viên pha chế (`Staff`) và quản lý (`Admin`) được cấp tài khoản riêng biệt — **nghiêm cấm dùng chung tài khoản** tại quầy thu ngân.
   - Bắt buộc mật khẩu > 12 ký tự, không tái sử dụng cho mạng xã hội/dịch vụ khác, thay đổi định kỳ 90 ngày/lần; bắt buộc bật MFA/2FA cho toàn bộ tài khoản Admin và khuyến nghị cho Staff.
   - Khi nhân viên nghỉ việc hoặc chuyển bộ phận, Quản trị viên phải thu hồi/vô hiệu hóa tài khoản trên `/Admin/Users` trong vòng **2 giờ**.
2. **Chính sách Bảo vệ Dữ liệu Khách hàng (PII & Thanh toán):**
   - Số điện thoại, địa chỉ giao hàng và lịch sử đơn hàng chỉ được truy cập phục vụ giao nhận; cấm chụp ảnh/sao chép danh sách khách hàng ra thiết bị cá nhân.
   - Không bao giờ lưu thông tin thẻ ngân hàng trên máy chủ Cà Phê Nắng (ủy thác toàn bộ qua cổng VNPay đạt chuẩn PCI-DSS).
3. **Chính sách Thiết bị Quầy & Mạng Wi-Fi:**
   - Tách riêng mạng Wi-Fi miễn phí cho khách ngồi quán (Guest VLAN) với mạng nội bộ máy POS/Bảng pha chế (Staff VLAN) để ngăn tấn công nghe lén (MITM) trong mạng LAN.

#### b. Đào tạo Nâng cao Nhận thức Định kỳ (Hàng quý / 6 tháng)
- **Nhân viên quán (Barista / Thu ngân):** Nhận diện email/tin nhắn giả mạo (Phishing) giả danh đối tác VNPay hoặc nhà cung cấp nguyên liệu; quy tắc khóa màn hình máy tính quầy khi rời vị trí (`Win + L`); không cắm USB lạ vào máy POS.
- **Đội ngũ IT / Lập trình viên:** Đào tạo định kỳ theo **OWASP Top 10**, thực hành Secure Coding Review trước khi merge code, quản lý secrets qua biến môi trường/Key Vault thay vì commit lên Git.

#### c. Quy trình Báo cáo & Ứng phó Sự cố Bảo mật (Incident Response — 6 bước NIST)
1. **Chuẩn bị (Preparation):** Duy trì hotline nội bộ `security@caphenang.vn`, bộ kịch bản `restore-db`, danh sách liên hệ VNPay và nhà cung cấp Hosting/Cloudflare.
2. **Phát hiện & Báo cáo (Detection):** Nhân viên báo ngay khi thấy đơn hàng bất thường hoặc đăng nhập lạ; hệ thống cảnh báo khi `SecurityAuditLogs` phát hiện đột biến `WAF_*`, `LOGIN_LOCKED_OUT` hoặc `RATE_LIMIT_EXCEEDED`.
3. **Khoanh vùng (Containment):** Chặn IP tấn công trên `/Admin/Security` (hoặc bật chế độ *"Under Attack Mode"* trên Cloudflare), tạm khóa tài khoản nghi ngờ bị chiếm đoạt.
4. **Xử lý tận gốc (Eradication):** Vá lỗ hổng mã nguồn, xoay vòng (rotate) khóa `VnPay:HashSecret`, khóa DataProtection và ép đặt lại mật khẩu tài khoản bị ảnh hưởng.
5. **Khôi phục (Recovery):** Khôi phục cơ sở dữ liệu sạch từ bản sao lưu ngoại tuyến gần nhất (xác minh SHA-256 & `PRAGMA integrity_check`), giám sát chặt 72 giờ sau sự cố.
6. **Rút kinh nghiệm (Lessons Learned):** Lập biên bản hậu kiểm (Post-mortem), cập nhật quy tắc WAF và bổ sung tình huống vào buổi đào tạo bảo mật quý tới.

---

### 5.2. Chiến lược Phòng chống Tấn công DDoS Đa tầng

Đối với website đặt món trực tuyến có lưu lượng tăng đột biến vào giờ cao điểm (07:30–09:30 sáng và 13:00–14:30 trưa), hệ thống Cà Phê Nắng áp dụng kiến trúc phòng thủ **3 lớp (Defense-in-Depth)**:

1. **Lớp 1 — Mạng biên CDN & Dịch vụ Anti-DDoS chuyên nghiệp (Layer 3 / 4 / 7):**
   - Triển khai **Cloudflare** (hoặc **Viettel AntiDDoS / VNPT AntiDDoS** tại Việt Nam) làm lớp Proxy phía trước máy chủ gốc.
   - Ẩn hoàn toàn địa chỉ IP thật của máy chủ gốc (Origin IP) và cấu hình Firewall máy chủ chỉ cho phép cổng 80/443 nhận lưu lượng từ dải IP của Cloudflare/CDN.
   - Phân phối nội dung tĩnh (ảnh sản phẩm, CSS, JS) qua CDN Edge giúp giảm 60–80% tải băng thông cho máy chủ gốc, đồng thời lọc lưu lượng SYN Flood, UDP Flood và Botnet HTTP Flood theo thời gian thực (JS Challenge / Managed Ruleset).
2. **Lớp 2 — Reverse Proxy Nginx (`deploy/nginx-cafeweb.conf`):**
   - Giới hạn băng thông kết nối đồng thời (`limit_conn cafe_conn 25;`), giới hạn kích thước gói tin (`client_max_body_size 2m;`), và `limit_req_zone` (20 req/s toàn cục, 5 req/phút cho trang đăng nhập) giúp loại bỏ lưu lượng bất thường trước khi chạm vào ứng dụng .NET.
3. **Lớp 3 — Tầng ứng dụng ASP.NET Core (`Program.cs`, `WafMiddleware`, `CafeRealtimeHub`):**
   - Tích hợp `AddRateLimiter` (Global 100 req/phút/IP, Auth 8 req/phút/IP trả `HTTP 429`), giới hạn `MaxRequestBodySize = 2 MB`, giới hạn `SignalR MaximumReceiveMessageSize = 16 KB` và rate-limit 5 tin nhắn / 10 giây trên khung chat trực tuyến để chống tấn công cạn kiệt tài nguyên (Application-layer DoS).

---

### 5.3. Giám sát Liên tục, Audit Bảo mật Định kỳ & Văn hóa Bảo mật

1. **Tích hợp Giám sát Log Tập trung (SIEM):**
   - Cấu hình **Filebeat / Wazuh Agent** đọc trực tiếp thư mục `logs/security-*.jsonl` của `CafeWeb` cùng access/error log của Nginx để đẩy về cụm **ELK Stack (Elasticsearch – Logstash – Kibana)** hoặc **Wazuh SIEM**.
   - Thiết lập các quy tắc cảnh báo thời gian thực (Telegram/Email/Slack Alert):
     - ≥ 10 lần `LOGIN_FAILED` trong 2 phút từ cùng 1 IP → Cảnh báo **Credential Stuffing / Brute-force**.
     - Xuất hiện bất kỳ sự kiện `WAF_SQL_INJECTION`, `VNPAY_INVALID_SIGNATURE` hoặc `BACKUP_INTEGRITY_FAILED` → Cảnh báo **Critical** tức thì cho Quản trị viên.
     - Đăng nhập Admin vào khung giờ bất thường (00:00–05:00 sáng) hoặc từ quốc gia lạ → Cảnh báo xác minh khẩn cấp.
2. **Kế hoạch Audit Bảo mật & Kiểm thử Xâm nhập (Penetration Testing) Định kỳ:**
   - **Hàng tuần (Tự động hóa CI/CD):** Quét lỗ hổng thư viện (`dotnet list package --vulnerable`) và quét tĩnh mã nguồn (SAST với GitHub CodeQL / SonarQube).
   - **Hàng quý (Đánh giá nội bộ):** Rà soát quyền truy cập trên `/Admin/Users` (Periodic Access Review), kiểm thử tự động bằng **OWASP ZAP** trên môi trường Staging, kiểm tra điểm SSL Labs (mục tiêu hạng **A+**), diễn tập phục hồi DB từ bản sao lưu.
   - **Hàng năm (Bên thứ ba độc lập):** Thuê đơn vị kiểm thử xâm nhập (Pentest) thực hiện đánh giá Black-box/Grey-box toàn diện (Web App + API thanh toán VNPay + SignalR WebSocket + Hạ tầng máy chủ) trong chu kỳ 1–2 tháng/năm để phát hiện và khắc phục sớm các lỗ hổng phức tạp.
3. **Xây dựng Văn hóa Bảo mật:**
   - Đưa tiêu chí tuân thủ bảo mật (bật 2FA, không chia sẻ mật khẩu, hoàn thành bài tập nhận diện Phishing) vào đánh giá vận hành định kỳ của quán.
   - Tổ chức buổi chia sẻ ngắn (15–30 phút) hàng quý về các thủ đoạn lừa đảo trực tuyến mới nhắm vào ngành F&B để toàn bộ đội ngũ cùng chủ động bảo vệ khách hàng và uy tín thương hiệu **Cà Phê Nắng**.
