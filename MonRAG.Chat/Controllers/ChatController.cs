using Microsoft.AspNetCore.Mvc;
using MonRAG.Shared.Models;
using System.Net.Http.Json;

namespace MonRAG.Chat.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ChatController : ControllerBase
{
    private readonly IHttpClientFactory _httpClientFactory;

    public ChatController(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    [HttpPost]
    public async Task SendMessage([FromBody] ChatRequest request)
    {
        Response.Headers.Append("Content-Type", "text/event-stream");
        Response.Headers.Append("Cache-Control", "no-cache");
        Response.Headers.Append("Connection", "keep-alive");

        // Déléguer à l'Orchestrator
        var client = _httpClientFactory.CreateClient("orchestrator");
        var orchestratorResponse = await client.PostAsJsonAsync(
            "/api/pipeline/chat", request
        );

        var stream = await orchestratorResponse.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        while (!reader.EndOfStream)
        {
            var line = await reader.ReadLineAsync();
            if (line != null)
            {
                await Response.WriteAsync(line + "\n");
                await Response.Body.FlushAsync();
            }
        }
    }

    [HttpGet("health")]
    public IActionResult Health() => Ok(new { status = "ok", service = "chat" });
}