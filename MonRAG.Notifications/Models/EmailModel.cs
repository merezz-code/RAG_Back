namespace MonRAG.Notifications.Models;

using global::MonRAG.Notification.Models;


public class EmailRequest
{
    public string To { get; set; } = "";
    public string? Cc { get; set; }
    public string? Bcc { get; set; }
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public bool IsHtml { get; set; } = true;

    // Classification
    public NotificationType Type { get; set; } = NotificationType.Automatic;
    public string? Category { get; set; }
    public string? SentBy { get; set; }

    // Lien avec une entité
    public string? ReferenceId { get; set; }
    public string? ReferenceType { get; set; }
}


public class EmailResponse
{
    public bool Success { get; set; }
    public string? Message { get; set; }
    public Guid? LogId { get; set; }  // pour traçabilité
}
