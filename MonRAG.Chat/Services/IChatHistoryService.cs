using MonRAG.Chat.Models;

namespace MonRAG.Chat.Services;

public interface IChatHistoryService
{
    Task<GetAllChatsResponse> GetAllChatsAsync(string userId);
    Task<ChatSession?> GetChatByIdAsync(string id, string userId);
    Task<ChatSession> SaveChatAsync(SaveChatRequest request, string userId);
    Task ChangeChatNameAsync(ChangeChatNameRequest request, string userId);
    Task DeleteChatAsync(DeleteChatRequest request, string userId);
}