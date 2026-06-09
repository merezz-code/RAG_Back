using Microsoft.EntityFrameworkCore;
using MonRAG.Chat.Data;
using MonRAG.Chat.Models;
using MonRAG.Shared.Models;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MonRAG.Chat.Services;

public sealed class ChatService(
    IHttpClientFactory httpClientFactory,
    ChatDbContext db,
    ILogger<ChatService> logger) : IChatService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };
    // Dans ChatService.cs, remplace Encoding.UTF8 par UTF8NoBOM
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false); // ← false = pas de BOM

    

    public async Task<List<RerankedDoc>?> StreamChatAsync(
        PostPromptRequest request,
        string userId,
        string? sessionId,
        HttpResponse httpResponse,
        CancellationToken ct)
    {
        // ✅ NE PAS redéfinir ContentType ici — le controller l'a déjà positionné
        var answerBuffer = new StringBuilder();
        var sources = new List<RerankedDoc>();

        try
        {
            var client = httpClientFactory.CreateClient("Orchestrator");
            var body = JsonSerializer.Serialize(new
            {
                question = request.Messages?.LastOrDefault()?.Content ?? "",
                collection = "eurotax_docs",
                conversationId = sessionId,
                history = await GetHistoryAsync(sessionId, ct)
            }, JsonOpts);

            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            var upstream = await client.PostAsync("/pipeline/chat", content, ct);

            if (!upstream.IsSuccessStatusCode)
            {
                // ✅ Réponse d'erreur au format attendu par le frontend
                var errorPayload = JsonSerializer.Serialize(new
                {
                    text = "Une erreur est survenue lors de la génération de la réponse.",
                    json = new { reranked_docs = Array.Empty<object>() }
                }, JsonOpts);
                
                var errorBytes = Encoding.UTF8.GetBytes(errorPayload);
                await httpResponse.Body.WriteAsync(errorBytes, ct);
                return null;
            }

            await using var stream = await upstream.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(
                stream,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false)
            );

            while (!reader.EndOfStream && !ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (string.IsNullOrEmpty(line) || !line.StartsWith("data: ")) continue;

                var raw = line[6..];
                if (raw == "[DONE]") break;

                try
                {
                    using var doc = JsonDocument.Parse(raw);
                    var root = doc.RootElement;

                    if (root.TryGetProperty("sources", out var srcEl))
                    {
                        sources = JsonSerializer.Deserialize<List<RerankedDoc>>(
                            srcEl.GetRawText()) ?? new();   // ← sans JsonOpts CamelCase !
                        logger.LogInformation("Sources reçues SSE: {Count}", sources.Count);
                        continue;
                    }
                    if (root.TryGetProperty("token", out var tokenEl))
                    {
                        answerBuffer.Append(tokenEl.GetString());
                        continue;
                    }
                    if (root.TryGetProperty("error", out var errEl))
                    {
                        answerBuffer.Append(errEl.GetString());
                        break;
                    }
                }
                catch (JsonException ex)
                {
                    logger.LogWarning("SSE parse error: {Msg} raw={Raw}", ex.Message, raw);
                }
            }
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("StreamChatAsync annulé — User={UserId}", userId);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Erreur StreamChatAsync — User={UserId}", userId);
        }
        finally
        {
            logger.LogInformation("FINALLY — sources count={Count} answer={Len}chars",
                sources.Count, answerBuffer.Length);

            // ✅ Format attendu par le frontend (FileSourceDialog) :
            //    { object_name: string, citations: [{ content, page_number, score }] }
            var rerankedDocs = sources.Select(s => new Dictionary<string, object?>
            {
                ["type"] = "file",
                ["object_name"] = s.FileName,           // ← clé attendue par le frontend
                ["citations"] = sources
    .Select(s => $"{s.Content} (page {s.PageNumber})")
    .ToArray()
            }).ToList();

            var cleanAnswer = answerBuffer.ToString().Normalize(NormalizationForm.FormC);

            var result = new Dictionary<string, object?>
            {
                ["text"] = cleanAnswer,
                ["json"] = new Dictionary<string, object?>
                {
                    ["reranked_docs"] = rerankedDocs
                }
            };

            var json = JsonSerializer.Serialize(result);
            logger.LogInformation("JSON écrit → {Json}", json[..Math.Min(300, json.Length)]);

            var bytes = Utf8NoBom.GetBytes(json);
            await httpResponse.Body.WriteAsync(bytes, ct);
            await httpResponse.Body.FlushAsync(ct);
        }


        return sources;
    }

    // ─── Historique depuis DB ───────────────────────────────────────────────

    private async Task<List<ConversationTurn>> GetHistoryAsync(
        string? sessionId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !Guid.TryParse(sessionId, out var guid))
            return new();

        var messages = await db.ChatMessages
            .AsNoTracking()
            .Where(m => m.SessionId == guid)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(ct);

        var history = new List<ConversationTurn>();
        for (int i = 0; i + 1 < messages.Count; i += 2)
        {
            history.Add(new ConversationTurn
            {
                Question = messages[i].Content,
                Answer = messages[i + 1].Content
            });
        }
        return history;
    }

    // ─── Persistance session ────────────────────────────────────────────────
    // (conservé mais non appelé depuis StreamChatAsync — la persistence
    //  passe par ChatHistoryController.Save déclenché côté frontend)

    private async Task PersistSessionAsync(
        PostPromptRequest request,
        string fullAssistantResponse,
        string userId,
        string? sessionId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fullAssistantResponse)) return;

        try
        {
            ChatSession session;

            if (!string.IsNullOrWhiteSpace(sessionId)
                && Guid.TryParse(sessionId, out var guid))
            {
                session = await db.ChatSessions
                    .Include(s => s.Messages)
                    .FirstOrDefaultAsync(s => s.Id == guid && s.UserId == userId, ct);

                if (session == null) return;
            }
            else
            {
                session = new ChatSession
                {
                    UserId = userId,
                    Title = GenerateTitle(request.Messages.LastOrDefault()?.Content),
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                db.ChatSessions.Add(session);
            }

            var lastUserMessage = request.Messages.LastOrDefault(m => m.Role == "user");
            if (lastUserMessage != null)
            {
                session.Messages.Add(new ChatMessage
                {
                    SessionId = session.Id,
                    Role = "user",
                    Content = lastUserMessage.Content,
                    CreatedAt = DateTime.UtcNow
                });
            }

            session.Messages.Add(new ChatMessage
            {
                SessionId = session.Id,
                Role = "assistant",
                Content = fullAssistantResponse,
                CreatedAt = DateTime.UtcNow
            });

            session.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);

            logger.LogInformation(
                "Session {SessionId} persistée — {Chars} chars",
                session.Id, fullAssistantResponse.Length);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Erreur persistance session");
        }
    }

    private static string GenerateTitle(string? firstUserMessage)
    {
        if (string.IsNullOrWhiteSpace(firstUserMessage)) return "New Chat";
        var t = firstUserMessage.Trim();
        return t.Length > 60 ? t[..57] + "..." : t;
    }
}