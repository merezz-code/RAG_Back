// Services/EmailService.cs
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using MonRAG.Notification.Data;
using MonRAG.Notification.Models;
using MonRAG.Notifications.Models;
using System.Diagnostics;

namespace MonRAG.Notification.Services;

public class EmailService : IEmailService
{
    private readonly IConfiguration _config;
    private readonly NotificationDbContext _db;

    public EmailService(IConfiguration config, NotificationDbContext db)
    {
        _config = config;
        _db = db;
    }

    public async Task<EmailResponse> SendEmailAsync(EmailRequest request)
    {
        var fromAddress = _config["Email:From"]!;
        var sw = Stopwatch.StartNew();

        var log = new NotificationLog
        {
            To = request.To,
            Cc = request.Cc,
            Bcc = request.Bcc,
            Subject = request.Subject,
            Body = request.Body,
            IsHtml = request.IsHtml,
            Type = request.Type,
            Channel = "email",
            Category = request.Category,
            SentBy = request.SentBy ?? "system",
            FromAddress = fromAddress,
            ReferenceId = request.ReferenceId,
            ReferenceType = request.ReferenceType,
            CreatedAt = DateTime.UtcNow
        };

        try
        {
            var email = new MimeMessage();
            email.From.Add(MailboxAddress.Parse(fromAddress));
            email.To.Add(MailboxAddress.Parse(request.To));

            if (!string.IsNullOrEmpty(request.Cc))
                email.Cc.Add(MailboxAddress.Parse(request.Cc));

            if (!string.IsNullOrEmpty(request.Bcc))
                email.Bcc.Add(MailboxAddress.Parse(request.Bcc));

            email.Subject = request.Subject;
            email.Body = new TextPart(request.IsHtml ? "html" : "plain")
            {
                Text = request.Body
            };

            using var smtp = new SmtpClient();
            await smtp.ConnectAsync(
                _config["Email:SmtpHost"],
                int.Parse(_config["Email:SmtpPort"]!),
                SecureSocketOptions.StartTls);
            await smtp.AuthenticateAsync(
                _config["Email:Username"],
                _config["Email:Password"]);
            await smtp.SendAsync(email);
            await smtp.DisconnectAsync(true);

            sw.Stop();
            log.Success = true;
            log.SentAt = DateTime.UtcNow;
            log.DurationMs = sw.ElapsedMilliseconds;
        }
        catch (Exception ex)
        {
            sw.Stop();
            log.Success = false;
            log.ErrorMessage = ex.Message;
            log.DurationMs = sw.ElapsedMilliseconds;
        }
        finally
        {
            _db.NotificationLogs.Add(log);
            await _db.SaveChangesAsync();
        }

        return new EmailResponse
        {
            Success = log.Success,
            Message = log.Success ? "Email envoyé avec succès" : log.ErrorMessage,
            LogId = log.Id
        };
    }
}