using MonRAG.Shared.Models; // ✅ PostPromptRequest vit dans Shared

namespace MonRAG.Chat.Services;


public interface IChatService
{
    Task<List<RerankedDoc>?> StreamChatAsync(
        PostPromptRequest request,
        string userId,
        string? sessionId,
        HttpResponse httpResponse,
        CancellationToken ct);
}