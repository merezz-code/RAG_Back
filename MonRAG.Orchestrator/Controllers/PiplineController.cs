// MonRAG.Orchestrator/Controllers/PipelineController.cs

using Microsoft.AspNetCore.Mvc;
using MonRAG.Orchestrator.Services;
using MonRAG.Shared.Models;
using System.Text;
using System.Text.Json;

namespace MonRAG.Orchestrator.Controllers;

[ApiController]
[Route("pipeline")]
public class PipelineController : ControllerBase
{
    private readonly PipelineService _pipeline;
    private readonly ILowConfidenceNotifier _notifier;
    private readonly ILogger<PipelineController> _logger;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public PipelineController(
        PipelineService pipeline,
        ILowConfidenceNotifier notifier,
        ILogger<PipelineController> logger)
    {
        _pipeline = pipeline;
        _notifier = notifier;
        _logger = logger;
    }

    [HttpPost("chat")]
    public async Task Chat([FromBody] PipelineRequest request)
    {
        var ct = HttpContext.RequestAborted;

        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers["Cache-Control"] = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        if (string.IsNullOrWhiteSpace(request.Question))
        {
            await WriteEventAsync(new { error = "Question vide." });
            return;
        }

        var (sources, context, error) = await _pipeline.PrepareAsync(
            request.Question,
            request.Collection,
            ct,
            conversationId: request.ConversationId);

        if (error is not null)
        {
            await WriteEventAsync(new { error });
            return;
        }

        await WriteEventAsync(new { sources });

        // ── Stream LLM + collecte de la réponse complète ─────────────────────
        // On accumule la réponse pour pouvoir l'inclure dans l'email de notification.
        // Le stream n'est pas bloqué : chaque token est envoyé immédiatement.
        var fullAnswer = new StringBuilder();

        await foreach (var token in _pipeline.StreamLLMAsync(
            request.Question, context, request.History, ct))
        {
            fullAnswer.Append(token);
            await WriteEventAsync(new { token });
        }

        await Response.WriteAsync("data: [DONE]\n\n");
        await Response.Body.FlushAsync();

        // ── Notification low-confidence (après le stream, hors chemin critique) ──
        // On délègue à PipelineService.NotifyIfLowConfidenceAsync pour garder
        // la logique de seuil centralisée dans le service.
        await _pipeline.NotifyIfLowConfidenceAsync(
            question: request.Question,
            collection: request.Collection,
            sources: sources,
            answer: fullAnswer.ToString(),
            conversationId: request.ConversationId,
            conversationUrl: BuildConversationUrl(request.ConversationId),
            ct: ct);
        _logger.LogInformation(
    "NotifyIfLowConfidenceAsync => conversationId={ConversationId}, conversationUrl={ConversationUrl}",
     request.ConversationId,
     BuildConversationUrl(request.ConversationId));
    }

    [HttpGet("health")]
    public IActionResult Health() => Ok(new { status = "ok", service = "orchestrator" });

    // ── Helpers ───────────────────────────────────────────────────────────────

    private string BuildConversationUrl(string? conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId))
            return "";

        

        return $"http://localhost:5173/chat/{conversationId}";
    }

    private async Task WriteEventAsync(object payload)
    {
        var line = $"data: {JsonSerializer.Serialize(payload, JsonOpts)}\n\n";
        var bytes = new UTF8Encoding(false).GetBytes(line);
        await Response.Body.WriteAsync(bytes);
        await Response.Body.FlushAsync();
    }
}