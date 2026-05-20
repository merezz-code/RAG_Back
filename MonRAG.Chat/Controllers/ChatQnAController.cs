using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using MonRAG.Chat.Services;
using MonRAG.Shared.Models;

namespace MonRAG.Chat.Controllers;

[ApiController]
[Route("api/v1")]
public sealed class ChatQnAController(
    IChatService chatService,
    IMemoryCache cache,
    ILogger<ChatQnAController> logger) : ControllerBase
{
    private string UserId
    {
        get
        {
            if (HttpContext.Request.Headers.TryGetValue("X-User-Id", out var v)
                && !string.IsNullOrEmpty(v))
                return v.ToString();

            var claim = HttpContext.User.FindFirst("username")
                     ?? HttpContext.User.FindFirst("sub");
            return claim?.Value ?? "anonymous";
        }
    }

    public record IntelPostPromptRequest(string Text, string? History_Id);

    [HttpPost("chatqna")]
    public async Task PostPrompt(
        [FromBody] IntelPostPromptRequest request,
        CancellationToken cancellationToken)
    {
        var sessionId = request.History_Id
            ?? (HttpContext.Request.Headers.TryGetValue("X-Session-Id", out var sid)
                ? sid.ToString() : null);

        logger.LogInformation("ChatQnA → User={UserId} Session={SessionId}",
            UserId, sessionId ?? "new");

        // ✅ application/json — correspond au chemin handleChatJsonResponse du frontend
        Response.ContentType = "application/json; charset=utf-8";
        Response.Headers.CacheControl = "no-cache";
        logger.LogInformation("ContentType positionné: {CT}", Response.ContentType); // ← ajoute

        var internalRequest = new PostPromptRequest
        {
            Messages = new List<PostPromptMessage> { new("user", request.Text) },
            Parameters = null
        };

        var sources = await chatService.StreamChatAsync(
            internalRequest, UserId, sessionId,
            HttpContext.Response, cancellationToken);

        // Mise en cache des sources pour le save history
        var cacheKey = $"sources:{sessionId ?? UserId}";
        if (sources?.Any() == true)
        {
            cache.Set(cacheKey, sources, TimeSpan.FromMinutes(5));
            logger.LogInformation("Sources cachées → clé={Key} ({Count} docs)",
                cacheKey, sources.Count);
        }
    }
}