using MonRAG.Notifications.Models;

namespace MonRAG.Notification.Services;

public interface IEmailService
{
    Task<EmailResponse> SendEmailAsync(
        EmailRequest request);
}