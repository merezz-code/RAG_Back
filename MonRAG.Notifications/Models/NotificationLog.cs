// Models/NotificationLog.cs
namespace MonRAG.Notification.Models;

public enum NotificationType
{
    Automatic = 0,
    Positive = 1,
    Negative = 2
}
public class NotificationLog
{
    public Guid Id { get; set; } = Guid.NewGuid();

    // Destinataire
    public string To { get; set; } = "";
    public string? Cc { get; set; }
    public string? Bcc { get; set; }

    // Contenu
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public bool IsHtml { get; set; } = true;

    // Classification
    public NotificationType Type { get; set; } = NotificationType.Automatic;
    public string Channel { get; set; } = "email"; // email, sms, push...
    public string? Category { get; set; }  // ex: "auth", "ingestion", "chat"

    // Expéditeur
    public string? SentBy { get; set; }   // username ou "system"
    public string? FromAddress { get; set; }

    // Statut
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
    public int RetryCount { get; set; } = 0;

    // Timing
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt { get; set; }
    public long? DurationMs { get; set; }  // temps d'envoi en ms

    // Metadata
    public string? ReferenceId { get; set; }  // ex: userId, documentId
    public string? ReferenceType { get; set; } // ex: "User", "Document"
}