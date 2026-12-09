namespace CafeWeb.Middleware;

/// <summary>
/// Thiết lập bộ HTTP Security Headers chuẩn OWASP (tương đương Helmet) để chống XSS, Clickjacking, MIME Sniffing và Mixed Content.
/// </summary>
public class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;

            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
            headers["X-XSS-Protection"] = "0";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";

            // Content Security Policy chặt chẽ: không cho phép inline script ('unsafe-inline' cho script bị cấm hoàn toàn)
            // Chỉ cho phép ảnh nội bộ, Unsplash HTTPS và data URI (cho mã QR), đồng thời tự nâng cấp tài nguyên HTTP lên HTTPS.
            var csp = string.Join("; ",
                "default-src 'self'",
                "script-src 'self'",
                "style-src 'self' 'unsafe-inline'",
                "img-src 'self' https://images.unsplash.com data:",
                "font-src 'self' data:",
                "connect-src 'self' ws: wss:",
                "object-src 'none'",
                "base-uri 'self'",
                "form-action 'self' https://sandbox.vnpayment.vn",
                "frame-ancestors 'none'",
                "upgrade-insecure-requests");

            headers["Content-Security-Policy"] = csp;

            if (context.Request.IsHttps)
            {
                headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains; preload";
            }

            // Ẩn thông tin phiên bản máy chủ
            headers.Remove("Server");
            headers.Remove("X-Powered-By");

            return Task.CompletedTask;
        });

        await _next(context);
    }
}
