using Microsoft.AspNetCore.Mvc;
using MonRAG.Orchestrator.Services;
using MonRAG.Shared.Models;

namespace MonRAG.Orchestrator.Controllers;

[ApiController]
[Route("api/[controller]")]
public class PipelineController : ControllerBase
{
    private readonly PipelineService _pipeline;

    public PipelineController(PipelineService pipeline)
    {
        _pipeline = pipeline;
    }

    [HttpPost("chat")]
    public async Task Chat([FromBody] ChatRequest request)
    {
        Response.Headers.Append("Content-Type", "text/event-stream");
        Response.Headers.Append("Cache-Control", "no-cache");
        Response.Headers.Append("Connection", "keep-alive");

        var question = request.Messages.Last().Content;

        await foreach (var token in _pipeline.ExecuteRAGPipelineAsync(question))
        {
            await Response.WriteAsync($"data: {token}\n\n");
            await Response.Body.FlushAsync();
        }

        await Response.WriteAsync("data: [DONE]\n\n");
        await Response.Body.FlushAsync();
    }

    [HttpGet("health")]
    public IActionResult Health() => Ok(new { status = "ok", service = "orchestrator" });
}