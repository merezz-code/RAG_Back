using Microsoft.AspNetCore.Mvc;
using MonRAG.Orchestrator.Services;
using MonRAG.Shared.Models;
using System.Text.Json;

namespace MonRAG.Orchestrator.Controllers;

[ApiController]
[Route("pipeline")]
public class PipelineController : ControllerBase
{
    private readonly PipelineService _pipeline;
    private readonly ILogger<PipelineController> _logger;

    // ✅ Pas de CamelCase — les [JsonPropertyName] sur RerankedDoc font le travail
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public PipelineController(PipelineService pipeline, ILogger<PipelineController> logger)
    {
        _pipeline = pipeline;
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
            request.Question, request.Collection, ct);

        if (error is not null)
        {
            await WriteEventAsync(new { error });
            return;
        }

        // ✅ Sources sérialisées sans CamelCase → file_name, page_number respectés
        await WriteEventAsync(new { sources });

        await foreach (var token in _pipeline.StreamLLMAsync(
            request.Question, context, request.History, ct))
        {
            await WriteEventAsync(new { token });
        }

        await Response.WriteAsync("data: [DONE]\n\n");
        await Response.Body.FlushAsync();
    }

    [HttpGet("health")]
    public IActionResult Health() => Ok(new { status = "ok", service = "orchestrator" });

    private async Task WriteEventAsync(object payload)
    {
        await Response.WriteAsync(
            $"data: {JsonSerializer.Serialize(payload, JsonOpts)}\n\n");
        await Response.Body.FlushAsync();
    }
}