using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using MonRAG.Chat.Models;
using MonRAG.Chat.Services;
using MonRAG.Shared.Extensions;
using MonRAG.Shared.Models;
using System.Text.Json.Serialization;

namespace MonRAG.Chat.Controllers;

[ApiController]
[Route("v1/chat_history")]
public class ChatHistoryController : ControllerBase
{
    private readonly IChatHistoryService _historyService;
    private readonly ILogger<ChatHistoryController> _logger;
    private readonly IMemoryCache _cache;

    private string UserId =>
        HttpContext.Request.Headers.TryGetValue("X-User-Id", out var v) && !string.IsNullOrEmpty(v)
            ? v.ToString()
            : HttpContext.User.FindFirst("username")?.Value
              ?? HttpContext.User.FindFirst("sub")?.Value
              ?? "anonymous";

    public ChatHistoryController(IChatHistoryService historyService,
                                       ILogger<ChatHistoryController> logger, IMemoryCache cache)
    {
        _historyService = historyService;
        _logger = logger;
        _cache = cache;
    }

    // GET /v1/chat_history/get
    // GET /v1/chat_history/get?history_id=xxx
    [HttpGet("get")]
    public async Task<IActionResult> GetAll([FromQuery] string? history_id)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(history_id))
            {
                var session = await _historyService.GetChatByIdAsync(history_id, UserId);
                if (session == null) return NotFound();

                var messages = session.Messages?.ToList() ?? new();
                var turns = new List<object>();

                for (int i = 0; i + 1 < messages.Count; i += 2)
                {
                    var assistantMsg = messages[i + 1];

                    // ✅ reranked_docs comme liste de dictionnaires → toujours mutables côté JS
                    // ✅ Format attendu par le frontend (FileSourceDialog) :
                    //    { object_name: string, citations: [{ content, page_number, score }] }
                    var rerankedDocs = (assistantMsg.Sources ?? new())
                    .GroupBy(s => s.FileName)
                    .Select(g => new Dictionary<string, object?>
                    {
                        ["type"] = "file",
                        ["object_name"] = g.Key,

                        // ✅ IMPORTANT: string[] (ce que ton front attend)
                        ["citations"] = g.Select(s =>
                            $"{s.Content} (page {s.PageNumber})"
                        ).ToArray()
                    })
                    .ToList();

                    turns.Add(new
                    {
                        question = messages[i].Content,
                        answer = assistantMsg.Content,
                        metadata = new { reranked_docs = rerankedDocs }
                    });
                }

                return Ok(new
                {
                    id = session.Id.ToString(),
                    history_name = session.Title,
                    history = turns
                });
            }

            // GET ALL
            var response = await _historyService.GetAllChatsAsync(UserId);
            var result = (response?.Chats ?? new())
                .Select(c => new
                {
                    id = c.Id,
                    history_name = c.Title,
                    createdAt = c.CreatedAt,
                    updatedAt = c.UpdatedAt
                });

            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ChatHistoryLegacy GetAll error — history_id={Id}", history_id);
            return Ok(Array.Empty<object>());   // ← ne pas retourner 500, évite la boucle infinie
        }
    }

    // POST /v1/chat_history/save
    [HttpPost("save")]
    public async Task<IActionResult> Save([FromBody] IntelSaveChatRequest request)
    {
        // ✅ Chercher d'abord par sessionId, sinon par userId
        List<RerankedDoc>? cachedSources = null;

        if (!string.IsNullOrEmpty(request.Id)
            && _cache.TryGetValue($"sources:{request.Id}", out cachedSources))
        {
            _logger.LogInformation("Sources trouvées par sessionId={Id}", request.Id);
        }
        else if (_cache.TryGetValue($"sources:{UserId}", out cachedSources))
        {
            _logger.LogInformation("Sources trouvées par userId={UserId}", UserId);
            // Nettoyer la clé temporaire
            _cache.Remove($"sources:{UserId}");
        }
        else
        {
            _logger.LogWarning("Sources non trouvées en cache pour session={Id} user={UserId}",
                request.Id, UserId);
        }

        var messages = new List<ChatMessage>();
        var turns = request.History.ToList();

        for (int i = 0; i < turns.Count; i++)
        {
            messages.Add(new ChatMessage { Role = "user", Content = turns[i].Question });
            messages.Add(new ChatMessage
            {
                Role = "assistant",
                Content = turns[i].Answer,
                // ✅ Sources uniquement sur le DERNIER tour assistant
                Sources = (i == turns.Count - 1) ? cachedSources : null
            });
        }

        var isNew = string.IsNullOrEmpty(request.Id);
        var internalRequest = new SaveChatRequest
        {
            Id = request.Id,
            ExistingSessionId = request.Id,
            Title = isNew
                                ? (turns.FirstOrDefault()?.Question.Truncate(50) ?? "New Chat")
                                : "",
            Messages = messages
        };
        _logger.LogInformation(
    "SAVE session={Id} messages={Count}",
    request.Id,
    messages.Count);

        foreach (var m in messages)
        {
            _logger.LogInformation(
                "MSG role={Role} content={Content}",
                m.Role,
                m.Content);
        }

        var session = await _historyService.SaveChatAsync(internalRequest, UserId);
        return Ok(new { id = session.Id.ToString(), history_name = session.Title });
    }

    // POST /v1/chat_history/change_name
    [HttpPost("change_name")]
    public async Task<IActionResult> ChangeName([FromBody] ChangeNameLegacyDto dto)
    {
        await _historyService.ChangeChatNameAsync(
            new ChangeChatNameRequest(dto.Id, dto.HistoryName),
            UserId);
        return Ok();
    }

    // DELETE /v1/chat_history/delete?history_id=xxx
    [HttpDelete("delete")]
    public async Task<IActionResult> Delete([FromQuery] string history_id)
    {
        await _historyService.DeleteChatAsync(
            new DeleteChatRequest(history_id),
            UserId);
        return NoContent();
    }

    public record ChangeNameLegacyDto(
        string Id,
        [property: JsonPropertyName("history_name")] string HistoryName
    );
}