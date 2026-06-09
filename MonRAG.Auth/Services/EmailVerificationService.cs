using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using System.Net.Mail;
using SmtpClient = MailKit.Net.Smtp.SmtpClient;


namespace MonRAG.Auth.Services;

public class EmailVerificationService(IConfiguration config, ILogger<EmailVerificationService> logger)
{
    public string GenerateToken() =>
        Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
               .Replace("+", "-").Replace("/", "_").Replace("=", "");

    public async Task SendVerificationEmailAsync(string toEmail, string toName, string token)
    {
        var gatewayBase = config["Auth:GatewayUrl"] ?? "http://localhost:5000";
        var verifyUrl = $"{gatewayBase}/api/v1/auth/verify-email?token={Uri.EscapeDataString(token)}";

        var frontendBase = config["Frontend:BaseUrl"] ?? "http://localhost:5173";

        var smtp = config.GetSection("Smtp");
        var from = smtp["From"] ?? "noreply@monrag.local";
        var fromName = smtp["FromName"] ?? "MonRAG";

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(fromName, from));
        message.To.Add(new MailboxAddress(toName, toEmail));
        message.Subject = "Activez votre compte MonRAG";

        var html = $"""
            <!DOCTYPE html>
            <html>
            <body style="font-family:Inter,system-ui,sans-serif;background:#f3f3f1;margin:0;padding:32px;">
              <div style="max-width:480px;margin:0 auto;background:#fff;border-radius:16px;
                          border:1px solid #e5e7eb;padding:40px;">
                <div style="display:flex;align-items:center;gap:10px;margin-bottom:32px;">
                  <div style="width:36px;height:36px;background:#7F77DD;border-radius:10px;
                               display:flex;align-items:center;justify-content:center;">
                    <span style="color:#fff;font-size:18px;">◈</span>
                  </div>
                  <span style="font-size:18px;font-weight:500;color:#111827;">MonRAG</span>
                </div>

                <h2 style="font-size:20px;font-weight:600;color:#111827;margin:0 0 8px;">
                  Activez votre compte
                </h2>
                <p style="color:#6b7280;font-size:14px;margin:0 0 28px;line-height:1.6;">
                  Bonjour <strong>{toName}</strong>,<br/>
                  Cliquez sur le bouton ci-dessous pour activer votre compte MonRAG.
                  Ce lien expire dans <strong>24 heures</strong>.
                </p>

                <a href="{verifyUrl}"
                   style="display:block;text-align:center;background:#7F77DD;color:#fff;
                          text-decoration:none;padding:12px 24px;border-radius:10px;
                          font-size:14px;font-weight:500;">
                  Activer mon compte
                </a>

                <p style="color:#9ca3af;font-size:12px;margin:24px 0 0;text-align:center;">
                  Si vous n'avez pas créé de compte, ignorez cet email.
                </p>
              </div>
            </body>
            </html>
            """;

        var body = new BodyBuilder { HtmlBody = html };
        message.Body = body.ToMessageBody();

        try
        {
            using var client = new SmtpClient();
            var host = smtp["Host"] ?? "localhost";
            var port = int.Parse(smtp["Port"] ?? "587");
            var useSsl = bool.Parse(smtp["UseSsl"] ?? "false");

            await client.ConnectAsync(host, port,
                useSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable);

            var user = smtp["Username"];
            var pass = smtp["Password"];
            if (!string.IsNullOrEmpty(user))
                await client.AuthenticateAsync(user, pass);

            await client.SendAsync(message);
            await client.DisconnectAsync(true);

            logger.LogInformation("Email de vérification envoyé à {Email}", toEmail);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Échec envoi email de vérification à {Email}", toEmail);
            throw;
        }
    }
}