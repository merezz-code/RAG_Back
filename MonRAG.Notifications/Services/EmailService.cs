using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using MonRAG.Notifications.Models;

namespace MonRAG.Notification.Services;

public class EmailService : IEmailService
{
    private readonly IConfiguration _configuration;

    public EmailService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public async Task<EmailResponse> SendEmailAsync(
        EmailRequest request)
    {
        try
        {
            var email = new MimeMessage();

            email.From.Add(
                MailboxAddress.Parse(
                    _configuration["Email:From"]));

            email.To.Add(
                MailboxAddress.Parse(
                    request.To));

            email.Subject = request.Subject;

            email.Body = new TextPart("html")
            {
                Text = request.Body
            };

            using var smtp = new SmtpClient();

            await smtp.ConnectAsync(
                _configuration["Email:SmtpHost"],
                int.Parse(
                    _configuration["Email:SmtpPort"]!),
                SecureSocketOptions.StartTls);

            await smtp.AuthenticateAsync(
                _configuration["Email:Username"],
                _configuration["Email:Password"]);

            await smtp.SendAsync(email);

            await smtp.DisconnectAsync(true);

            return new EmailResponse
            {
                Success = true,
                Message = "Email envoyé avec succès"
            };
        }
        catch (Exception ex)
        {
            return new EmailResponse
            {
                Success = false,
                Message = ex.Message
            };
        }
    }
}
