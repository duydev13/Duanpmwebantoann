using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using CafeWeb.Services;

namespace CafeWeb.Middleware;

/// <summary>
/// Tường lửa ứng dụng web (WAF) tầng ứng dụng: kiểm soát IP đáng ngờ, lọc và chặn SQL Injection, XSS, Path Traversal, Command Injection.
/// </summary>
public class WafMiddleware
{
    private const int MaxInspectBodyBytes = 32 * 1024; // 32 KB

    private static readonly (string RuleName, Regex Pattern)[] Rules =
    [
        ("SQL_INJECTION", new Regex(
            @"(?i)(\bunion\b\s+\b(all\s+)?select\b|\bselect\b.+\bfrom\b\s+\w+|'\s*or\s*'?\d+'?\s*=\s*'?\d+|'\s*or\s+true\b|;\s*(drop|delete|truncate|alter|exec|execute)\s+|xp_cmdshell|information_schema|\bsleep\s*\(\s*\d+\s*\)|waitfor\s+delay|benchmark\s*\()",
            RegexOptions.Compiled | RegexOptions.CultureInvariant)),

        ("XSS_ATTACK", new Regex(
            @"(?i)(<\s*script\b|</\s*script\s*>|javascript\s*:|vbscript\s*:|on(error|load|click|mouseover|focus|blur|submit)\s*=|<\s*iframe\b|<\s*svg\b[^>]*on\w+\s*=|<\s*img\b[^>]*onerror\s*=|document\.(cookie|domain|write)|window\.location)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant)),

        ("PATH_TRAVERSAL", new Regex(
            @"(?i)(\.\./|\.\.\\|%2e%2e%2f|%2e%2e/|%2e%2e\\|/etc/passwd|/etc/shadow|c:\\windows\\win\.ini|boot\.ini)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant)),

        ("COMMAND_INJECTION", new Regex(
            @"(?i)(;\s*(cat|ls|whoami|id|uname|curl|wget|nc|bash|sh|powershell|cmd)\b|\|\s*(cat|whoami|id|sh|bash|powershell)\b|`[^`]+`|\$\([^)]+\))",
            RegexOptions.Compiled | RegexOptions.CultureInvariant))
    ];

    private static readonly HashSet<string> StaticExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".css", ".js", ".png", ".jpg", ".jpeg", ".gif", ".ico", ".svg", ".woff", ".woff2", ".map"
    };

    private static readonly HashSet<string> SkippedFormFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "__RequestVerificationToken", "Password", "ConfirmPassword", "CurrentPassword", "NewPassword", "ConfirmNewPassword"
    };

    private readonly RequestDelegate _next;

    public WafMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        IpBlacklistService blacklistService,
        SecurityAuditService auditService)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        var extension = Path.GetExtension(path);
        if (!string.IsNullOrEmpty(extension) && StaticExtensions.Contains(extension))
        {
            await _next(context);
            return;
        }

        var clientIp = SecurityAuditService.GetClientIp(context);

        // 1. Kiểm tra IP có nằm trong danh sách bị chặn hay không
        var activeBlock = await blacklistService.GetActiveBlockAsync(clientIp);
        if (activeBlock is not null)
        {
            await auditService.LogAsync(
                context,
                "WAF_BLOCKED_IP",
                "Warning",
                $"Từ chối truy cập từ IP đang bị chặn {clientIp}. Lý do chặn: {activeBlock.Reason}");

            await WriteBlockedResponseAsync(
                context,
                "Địa chỉ IP của bạn đang bị tạm khóa bởi hệ thống bảo vệ WAF.",
                "IP_BLACKLISTED");
            return;
        }

        // 2. Quét URL Path, QueryString và Header đáng ngờ
        var rawTarget = WebUtility.UrlDecode($"{path}{context.Request.QueryString}");
        var matchedRule = MatchRule(rawTarget);

        if (matchedRule is null)
        {
            var userAgent = context.Request.Headers.UserAgent.ToString();
            matchedRule = MatchRule(userAgent);
        }

        // 3. Quét dữ liệu POST/PUT Form hoặc JSON Body
        if (matchedRule is null &&
            (HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method)))
        {
            matchedRule = await InspectBodyAsync(context);
        }

        if (matchedRule is not null)
        {
            await auditService.LogAsync(
                context,
                $"WAF_{matchedRule}",
                "Critical",
                $"WAF phát hiện và chặn yêu cầu nghi vấn [{matchedRule}] từ IP {clientIp} tới {context.Request.Method} {path}");

            await blacklistService.RecordViolationAsync(clientIp, matchedRule, context);

            await WriteBlockedResponseAsync(
                context,
                $"Yêu cầu bị từ chối bởi Tường lửa Ứng dụng Web (WAF) do phát hiện mẫu tấn công ({matchedRule}).",
                matchedRule);
            return;
        }

        await _next(context);
    }

    private static string? MatchRule(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        foreach (var (ruleName, pattern) in Rules)
        {
            if (pattern.IsMatch(input))
            {
                return ruleName;
            }
        }

        return null;
    }

    private static async Task<string?> InspectBodyAsync(HttpContext context)
    {
        if (context.Request.HasFormContentType)
        {
            context.Request.EnableBuffering();
            var form = await context.Request.ReadFormAsync();
            foreach (var field in form)
            {
                if (SkippedFormFields.Contains(field.Key))
                {
                    continue;
                }

                var rule = MatchRule(field.Value.ToString());
                if (rule is not null)
                {
                    return rule;
                }
            }

            if (context.Request.Body.CanSeek)
            {
                context.Request.Body.Position = 0;
            }

            return null;
        }

        if (context.Request.ContentType?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true &&
            (context.Request.ContentLength ?? 0) <= MaxInspectBodyBytes)
        {
            context.Request.EnableBuffering();
            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            var body = await reader.ReadToEndAsync();
            context.Request.Body.Position = 0;
            return MatchRule(body);
        }

        return null;
    }

    private static async Task WriteBlockedResponseAsync(HttpContext context, string message, string ruleCode)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;

        var isAjax = string.Equals(context.Request.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase) ||
                     context.Request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);

        if (isAjax)
        {
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(new
            {
                error = "WAF_BLOCKED",
                rule = ruleCode,
                message
            });
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        var encodedMsg = WebUtility.HtmlEncode(message);
        var encodedRule = WebUtility.HtmlEncode(ruleCode);
        await context.Response.WriteAsync($$"""
            <!DOCTYPE html>
            <html lang="vi">
            <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                <title>403 - Bị chặn bởi WAF | Cà Phê Nắng</title>
                <style>
                    body { font-family: system-ui, -apple-system, sans-serif; background: #1c1410; color: #f8f1e7; display: flex; align-items: center; justify-content: center; min-height: 100vh; margin: 0; padding: 1.5rem; }
                    .box { max-width: 560px; background: #2b1f19; border: 1px solid #d97706; border-radius: 16px; padding: 2rem; box-shadow: 0 20px 50px rgba(0,0,0,0.45); }
                    h1 { margin-top: 0; color: #f59e0b; font-size: 1.5rem; }
                    .code { display: inline-block; background: rgba(239,68,68,0.2); color: #fca5a5; padding: 0.25rem 0.65rem; border-radius: 999px; font-size: 0.85rem; font-weight: 600; margin-bottom: 1rem; }
                    p { line-height: 1.6; color: #e7ddd3; }
                    a { display: inline-block; margin-top: 1rem; padding: 0.6rem 1.2rem; background: #f59e0b; color: #1c1410; text-decoration: none; border-radius: 999px; font-weight: 600; }
                </style>
            </head>
            <body>
                <div class="box">
                    <span class="code">HTTP 403 · {{encodedRule}}</span>
                    <h1>Truy cập bị chặn bởi Tường lửa Ứng dụng Web (WAF)</h1>
                    <p>{{encodedMsg}}</p>
                    <p>Sự kiện này đã được ghi nhận vào nhật ký giám sát bảo mật của hệ thống Cà Phê Nắng.</p>
                    <a href="/">Quay về trang chủ</a>
                </div>
            </body>
            </html>
            """);
    }
}
