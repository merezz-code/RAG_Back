namespace MonRAG.Shared.Models;

public class ChatHistoryDto
{
    public string Role { get; set; } = string.Empty; // "user" ou "assistant"
    public string Message { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}

public class ChatSessionResponse
{
    public string ConversationId { get; set; } = string.Empty;
    public string AssistantAnswer { get; set; } = string.Empty;
    public List<ChatHistoryDto> History { get; set; } = new();
}