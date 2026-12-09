namespace CafeWeb.Models;

public class SecurityAuditLog
{
    public int Id { get; set; }

    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;

    public string EventType { get; set; } = string.Empty;

    public string Severity { get; set; } = "Info";

    public string UserEmail { get; set; } = "Anonymous";

    public string UserRole { get; set; } = "Guest";

    public string IpAddress { get; set; } = string.Empty;

    public string UserAgent { get; set; } = string.Empty;

    public string RequestPath { get; set; } = string.Empty;

    public string HttpMethod { get; set; } = string.Empty;

    public string Details { get; set; } = string.Empty;
}
