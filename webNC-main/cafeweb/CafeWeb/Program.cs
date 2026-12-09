using System.Threading.RateLimiting;
using CafeWeb.Data;
using CafeWeb.Hubs;
using CafeWeb.Middleware;
using CafeWeb.Models;
using CafeWeb.Security;
using CafeWeb.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Tắt header Server trên Kestrel và giới hạn kích thước request body chống DoS
builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = 2 * 1024 * 1024; // 2 MB
});

// Hỗ trợ nạp file cấu hình bí mật cục bộ (không đưa lên Git)
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

// Cấu hình lưu khóa Data Protection cục bộ trong App_Data (đã loại trừ trong .gitignore)
var keyRingDir = new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "DataProtection-Keys"));
keyRingDir.Create();
builder.Services.AddDataProtection()
    .SetApplicationName("CafeWeb")
    .PersistKeysToFileSystem(keyRingDir);

// 1. MVC + Tự động kiểm tra Anti-Forgery Token (chống CSRF toàn cục cho mọi POST/PUT/DELETE)
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
});

builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = "CafeWeb.AntiForgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

// 2. SignalR (giới hạn kích thước tin nhắn chống flood bộ nhớ)
builder.Services.AddSignalR(options =>
{
    options.MaximumReceiveMessageSize = 16 * 1024; // 16 KB
});

// 3. Database & Repositories / Security Services
builder.Services.AddDbContext<CafeDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.Configure<VnPaySettings>(builder.Configuration.GetSection("VnPay"));
builder.Services.AddSingleton<TotpService>();
builder.Services.AddSingleton<SecurityAuditService>();
builder.Services.AddSingleton<IpBlacklistService>();
builder.Services.AddSingleton<DatabaseBackupService>();
builder.Services.AddScoped<UserRepository>();
builder.Services.AddScoped<ProductRepository>();
builder.Services.AddScoped<OrderRepository>();
builder.Services.AddScoped<VnPayService>();

// 4. Xác thực Cookie + Phân quyền RBAC chuẩn ASP.NET Core (Least Privilege)
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "CafeWeb.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.IsEssential = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
        options.SlidingExpiration = true;
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(SecurityRoles.Policies.RequireAdmin, policy =>
        policy.RequireAuthenticatedUser().RequireRole(SecurityRoles.Admin));

    options.AddPolicy(SecurityRoles.Policies.RequireStaffOrAdmin, policy =>
        policy.RequireAuthenticatedUser().RequireRole(SecurityRoles.Staff, SecurityRoles.Admin));

    options.AddPolicy(SecurityRoles.Policies.RequireAuthenticated, policy =>
        policy.RequireAuthenticatedUser());
});

// 5. Session được gia cố bảo mật
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.Cookie.Name = "CafeWeb.Session";
    options.IdleTimeout = TimeSpan.FromMinutes(30);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

// 6. Cấu hình HSTS (HTTP Strict Transport Security)
builder.Services.AddHsts(options =>
{
    options.Preload = true;
    options.IncludeSubDomains = true;
    options.MaxAge = TimeSpan.FromDays(365);
});

// 7. Rate Limiting chống Brute-Force và DDoS tầng ứng dụng
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Giới hạn toàn cục theo từng IP: 100 request / phút (bỏ qua file tĩnh để không gây chặn nhầm khi duyệt trang)
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        if (HttpMethods.IsGet(httpContext.Request.Method) || HttpMethods.IsHead(httpContext.Request.Method))
        {
            var path = httpContext.Request.Path.Value ?? string.Empty;
            if (path.StartsWith("/css/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/js/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/images/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/lib/", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".css", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
            {
                return RateLimitPartition.GetNoLimiter("static");
            }
        }

        var ip = SecurityAuditService.GetClientIp(httpContext);
        return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 100,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });

    // Chính sách nghiêm ngặt cho endpoint xác thực (Login / Register / 2FA): 8 request / phút / IP
    options.AddPolicy("auth", httpContext =>
    {
        var ip = SecurityAuditService.GetClientIp(httpContext);
        return RateLimitPartition.GetFixedWindowLimiter($"auth:{ip}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 8,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });

    options.OnRejected = async (context, cancellationToken) =>
    {
        var audit = context.HttpContext.RequestServices.GetRequiredService<SecurityAuditService>();
        var ip = SecurityAuditService.GetClientIp(context.HttpContext);
        await audit.LogAsync(
            context.HttpContext,
            "RATE_LIMIT_EXCEEDED",
            "Warning",
            $"IP {ip} vượt quá ngưỡng tần suất truy cập cho phép tại {context.HttpContext.Request.Path}.");

        context.HttpContext.Response.Headers.RetryAfter = "60";
        context.HttpContext.Response.ContentType = "text/plain; charset=utf-8";
        await context.HttpContext.Response.WriteAsync(
            "Quá nhiều yêu cầu từ địa chỉ IP của bạn. Vui lòng thử lại sau 60 giây (HTTP 429).",
            System.Text.Encoding.UTF8,
            cancellationToken);
    };
});

// Hỗ trợ Reverse Proxy (Nginx / Cloudflare) truyền đúng X-Forwarded-Proto & IP gốc
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CafeDbContext>();
    var totp = scope.ServiceProvider.GetRequiredService<TotpService>();
    DbInitializer.Initialize(db, totp);
}

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// Chuyển hướng HTTP sang HTTPS (bật ở Production hoặc khi chạy profile HTTPS)
if (!app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Security:ForceHttpsRedirection"))
{
    app.UseHttpsRedirection();
}

// 1. Security Headers (HSTS, CSP, X-Frame-Options, nosniff, ...)
app.UseMiddleware<SecurityHeadersMiddleware>();

// 2. Tường lửa ứng dụng web (WAF) & Kiểm soát IP đáng ngờ
app.UseMiddleware<WafMiddleware>();

app.UseRouting();

// 3. Rate Limiter đặt sau UseRouting() để áp dụng cả GlobalLimiter lẫn [EnableRateLimiting("auth")]
app.UseRateLimiter();

app.UseSession();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapHub<CafeRealtimeHub>("/hubs/cafe");

app.Run();
