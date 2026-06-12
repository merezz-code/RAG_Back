// MonRAG.Orchestrator/Controllers/PipelineController.cs
//
// Expose deux flux :
//   POST /pipeline/chat      — RAG complet avec SSE streaming
//   POST /pipeline/ingest    — Ingestion document (extract→split→latechunk)
//
// La Gateway YARP route /pipeline/* → :5003 (Orchestrator).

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
    private readonly ILogger<PipelineController> _logger;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public PipelineController(
        PipelineService pipeline,
        ILogger<PipelineController> logger)
    {
        _pipeline = pipeline;
        _logger = logger;
    }

    // ═════════════════════════════════════════════════════════════════════════
    // CHAT  — SSE streaming
    // Flux : Guardrail(in) → Embed → Retrieve → Rerank → LLM → Guardrail(out)
    // ═════════════════════════════════════════════════════════════════════════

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

        // ── Phase 1 : Guardrail(in) → Embed → Retrieve → Rerank ──────────────
        PrepareResult prepared;
        try
        {
            prepared = await _pipeline.PrepareAsync(
                request.Question,
                request.Collection,
                ct,
                conversationId: request.ConversationId);
        }
        catch (GuardrailBlockedException gex)
        {
            _logger.LogWarning(
                "Chat bloqué par guardrail input — scanner={S}", gex.Scanner);
            await WriteEventAsync(new
            {
                error = gex.Message,
                blocked = true,
                phase = gex.Phase,
                triggeredScanner = gex.Scanner,
            });
            return;
        }

        if (prepared.Error is not null)
        {
            await WriteEventAsync(new { error = prepared.Error });
            return;
        }

        // Envoie les sources au frontend avant le premier token LLM
        await WriteEventAsync(new { sources = prepared.Sources });

        // ── Phase 2 : LLM streaming ────────────────────────────────────────────
        var fullAnswer = new StringBuilder();

        await foreach (var token in _pipeline.StreamLLMAsync(
            request.Question,
            prepared.Context,
            request.History,
            ct))
        {
            fullAnswer.Append(token);
            await WriteEventAsync(new { token });
        }

        // ── Phase 3 : Guardrail OUTPUT ────────────────────────────────────────
        // On vérifie la réponse complète avant d'envoyer [DONE].
        var answer = fullAnswer.ToString();
        try
        {
            await _pipeline.CheckOutputGuardrailAsync(answer, ct);
        }
        catch (GuardrailBlockedException gex)
        {
            _logger.LogWarning(
                "Chat bloqué par guardrail output — scanner={S}", gex.Scanner);
            await WriteEventAsync(new
            {
                error = "La réponse générée a été bloquée par les guardrails de sécurité.",
                blocked = true,
                phase = gex.Phase,
                triggeredScanner = gex.Scanner,
            });
            // On envoie quand même [DONE] pour que le frontend ferme le stream.
            await Response.WriteAsync("data: [DONE]\n\n");
            await Response.Body.FlushAsync();
            return;
        }

        await Response.WriteAsync("data: [DONE]\n\n");
        await Response.Body.FlushAsync();

        // ── Phase 4 : Notification low-confidence (hors chemin critique) ──────
        await _pipeline.NotifyIfLowConfidenceAsync(
            question: request.Question,
            collection: request.Collection,
            sources: prepared.Sources,
            answer: answer,
            conversationId: request.ConversationId,
            conversationUrl: BuildConversationUrl(request.ConversationId),
            ct: ct);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // INGESTION  — Extract → Split → LateChunk
    // Retourne les chunks vectorisés ; l'indexation Qdrant reste dans
    // MonRAG.Ingestion (separation of concerns).
    // ═════════════════════════════════════════════════════════════════════════

    [HttpPost("ingest")]
    public async Task<IActionResult> Ingest(
        IFormFile file,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { error = "Fichier manquant ou vide." });

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".pdf" or ".docx"))
            return BadRequest(new
            {
                error = $"Format non supporté : {ext}. Formats acceptés : .pdf, .docx"
            });

        _logger.LogInformation(
            "Ingestion request — file={F} size={S}",
            file.FileName, file.Length);

        await using var stream = file.OpenReadStream();

        var result = await _pipeline.PrepareIngestionAsync(stream, file.FileName, ct);

        if (result.Error is not null)
        {
            _logger.LogWarning(
                "Ingestion échouée — {F} : {E}", file.FileName, result.Error);
            return StatusCode(422, new { error = result.Error });
        }

        _logger.LogInformation(
            "✅ Ingestion OK — {F} : {N} chunks prêts",
            file.FileName, result.Chunks.Count);

        // Retourne les chunks + embeddings au service appelant (MonRAG.Ingestion)
        // qui se charge de les indexer dans Qdrant.
        return Ok(new
        {
            filename = result.Filename,
            totalChunks = result.Chunks.Count,
            chunks = result.Chunks.Select(c => new
            {
                chunkIndex = c.ChunkIndex,
                text = c.Text,
                source = c.Source,
                embedding = c.Embedding,
            }),
        });
    }

    // ── Health ────────────────────────────────────────────────────────────────

    [HttpGet("health")]
    public IActionResult Health() =>
        Ok(new { status = "ok", service = "orchestrator" });

    // ── Helpers ───────────────────────────────────────────────────────────────

    private string BuildConversationUrl(string? conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId)) return "";
        return $"http://localhost:5173/chat/{conversationId}";
    }

    private async Task WriteEventAsync(object payload)
    {
        var line = $"data: {JsonSerializer.Serialize(payload, JsonOpts)}\n\n";
        var bytes = Encoding.UTF8.GetBytes(line);
        await Response.Body.WriteAsync(bytes);
        await Response.Body.FlushAsync();
    }
}