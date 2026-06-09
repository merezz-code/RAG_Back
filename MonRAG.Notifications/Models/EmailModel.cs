namespace MonRAG.Notifications.Models;


public class EmailRequest
{
    public string To { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

}

public class EmailResponse
{
    public bool Success { get; set; }

    public string Message { get; set; } = string.Empty;
}
