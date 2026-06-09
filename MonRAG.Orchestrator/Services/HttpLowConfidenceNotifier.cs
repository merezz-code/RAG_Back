// MonRAG.Orchestrator/Services/HttpLowConfidenceNotifier.cs

using System.Text;
using System.Text.Json;

namespace MonRAG.Orchestrator.Services;

public class HttpLowConfidenceNotifier : ILowConfidenceNotifier
{
    private readonly HttpClient _http;
    private readonly string _recipient;
    private readonly ILogger<HttpLowConfidenceNotifier> _logger;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public HttpLowConfidenceNotifier(
        HttpClient http,
        IConfiguration config,
        ILogger<HttpLowConfidenceNotifier> logger)
    {
        _http   = http;
        _logger = logger;

        _recipient = config.GetSection("Notifications:Email:To")
                         .GetChildren()
                         .FirstOrDefault()?.Value
                     ?? config["Notifications:Email:To"]
                     ?? throw new InvalidOperationException(
                         "Notifications:Email:To not configured in appsettings.json");
    }

    public async Task NotifyAsync(LowConfidenceEvent evt, CancellationToken ct = default)
    {
        var pct     = evt.MaxScore * 100;
        var subject = $"[MonRAG] ⚠️ Réponse faible confiance — {pct:F1}% " +
                      $"(seuil {evt.Threshold * 100:F1}%)";

        var payload = new
        {
            to      = _recipient,
            subject,
            body    = BuildHtmlBody(evt),
        };

        var content = new StringContent(
            JsonSerializer.Serialize(payload, JsonOpts),
            Encoding.UTF8,
            "application/json");

        try
        {
            var response = await _http.PostAsync(
                "api/v1/notifications/email", content, ct);

            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation(
                    "📧 Low-confidence email sent → score={Score:F3} threshold={Threshold:F3} to={To}",
                    evt.MaxScore, evt.Threshold, _recipient);
            }
            else
            {
                var raw = await response.Content.ReadAsStringAsync(ct);
                _logger.LogWarning(
                    "Low-confidence email failed — HTTP {Status}: {Body}",
                    (int)response.StatusCode, raw);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Low-confidence notification failed (MonRAG.Notification unreachable?).");
        }
    }

    private static string BuildHtmlBody(LowConfidenceEvent evt)
    {
        var pct       = evt.MaxScore * 100;
        var threshold = evt.Threshold * 100;

        // Lien vers la conversation (frontend

        var convRow = !string.IsNullOrWhiteSpace(evt.ConversationUrl)
    ? $"""
      <tr>
        <td style="padding:6px 16px 6px 0;color:#6b7280;">
          Conversation
        </td>
        <td style="padding:6px 0;">
          <a href="{evt.ConversationUrl}" target="_blank">
            {evt.ConversationUrl}
          </a>
        </td>
      </tr>
      """
    : "";

        // Réponse générée (peut être vide si low-confidence avant LLM)
        var answerSection = !string.IsNullOrWhiteSpace(evt.Answer)
            ? $"""
              <div style="background:#fff7ed;border:1px solid #fed7aa;border-radius:8px;
                          padding:16px;margin-bottom:20px;">
                <p style="margin:0 0 10px;font-size:12px;font-weight:600;text-transform:uppercase;
                           letter-spacing:.05em;color:#9a3412;">Réponse générée</p>
                <p style="margin:0;font-size:14px;line-height:1.7;color:#111827;white-space:pre-wrap;">{System.Net.WebUtility.HtmlEncode(evt.Answer)}</p>
              </div>
              """
            : "";

        // Barre de score visuelle (largeur proportionnelle au score)
        var barWidth  = Math.Round(pct, 1);
        var barColor  = pct >= threshold ? "#22c55e" : pct >= threshold * 0.6 ? "#f59e0b" : "#ef4444";

        return $"""
            <!DOCTYPE html>
            <html lang="fr">
            <head><meta charset="UTF-8"/></head>
            <body style="font-family:system-ui,-apple-system,sans-serif;color:#111827;
                         max-width:640px;margin:0 auto;padding:32px 24px;background:#ffffff;">

              <!-- En-tête -->
              <div style="border-left:4px solid #f59e0b;padding:6px 16px;margin-bottom:28px;">
                <h2 style="margin:0 0 4px;font-size:18px;font-weight:600;">
                  ⚠️ Réponse avec faible confiance détectée
                </h2>
                <p style="margin:0;color:#6b7280;font-size:13px;">
                  MonRAG · Notification automatique · {evt.OccurredAt:dd/MM/yyyy à HH:mm:ss} UTC
                </p>
              </div>

              <!-- Barre de score -->
              <div style="margin-bottom:24px;">
                <div style="display:flex;justify-content:space-between;
                            font-size:13px;color:#6b7280;margin-bottom:6px;">
                  <span>Score de confiance</span>
                  <span style="font-weight:600;color:{barColor};">{pct:F1}% / seuil {threshold:F1}%</span>
                </div>
                <div style="background:#f3f4f6;border-radius:4px;height:8px;overflow:hidden;">
                  <div style="width:{barWidth}%;background:{barColor};height:100%;border-radius:4px;
                               transition:width .3s;"></div>
                </div>
              </div>

              <!-- Métriques -->
              <table style="width:100%;border-collapse:collapse;font-size:14px;margin-bottom:24px;">
                <tr style="background:#f9fafb;">
                  <td style="padding:6px 16px 6px 0;color:#6b7280;white-space:nowrap;">Sources retournées</td>
                  <td style="padding:6px 0;">{evt.SourceCount}</td>
                </tr>
                <tr>
                  <td style="padding:6px 16px 6px 0;color:#6b7280;white-space:nowrap;">Collection Qdrant</td>
                  <td style="padding:6px 0;">{evt.Collection}</td>
                </tr>
                {convRow}
              </table>

              <!-- Question -->
              <div style="background:#f0f9ff;border:1px solid #bae6fd;border-radius:8px;
                          padding:16px;margin-bottom:20px;">
                <p style="margin:0 0 10px;font-size:12px;font-weight:600;text-transform:uppercase;
                           letter-spacing:.05em;color:#0369a1;">Question posée</p>
                <p style="margin:0;font-size:15px;line-height:1.6;">{System.Net.WebUtility.HtmlEncode(evt.Question)}</p>
              </div>

              <!-- Réponse générée -->
              {answerSection}
              <hr style="border:none;border-top:1px solid #e5e7eb;margin:28px 0;"/>
              <p style="color:#9ca3af;font-size:12px;margin:0;line-height:1.6;">
                Ce message est envoyé automatiquement par MonRAG lorsque le score de reranking
                est inférieur au seuil <code style="background:#f3f4f6;padding:1px 4px;
                border-radius:3px;">low_confidence_threshold</code> configuré dans le panneau Admin.
              </p>

            </body>
            </html>
            """;
    }
}