namespace CafeWeb.Models;

public class BlockedIp
{
    public int Id { get; set; }

    public string IpAddress { get; set; } = string.Empty;

    public string Reason { get; set; } = string.Empty;

    public DateTime BlockedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? ExpiresAtUtc { get; set; }

    public int ViolationCount { get; set; }

    public bool IsPermanent { get; set; }

    public string BlockedBy { get; set; } = "WAF-AutoBan";

    public bool IsCurrentlyActive => IsPermanent || !ExpiresAtUtc.HasValue || ExpiresAtUtc.Value > DateTime.UtcNow;
}
