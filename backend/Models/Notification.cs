namespace backend.Models;

public class Notification
{
    public const int MaxMessageLength = 500;

    public int Id { get; set; }

    public int RecipientId { get; set; }                 // client or admin who receives it
    public User Recipient { get; set; } = null!;

    public required string Message { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}