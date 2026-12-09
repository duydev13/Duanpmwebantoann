namespace CafeWeb.Models;

public class ChatMessage
{
    public int Id { get; set; }

    public string SenderName { get; set; } = string.Empty;

    public string SenderRole { get; set; } = "Khách hàng";

    public string Message { get; set; } = string.Empty;

    public DateTime SentAt { get; set; } = DateTime.Now;
}
