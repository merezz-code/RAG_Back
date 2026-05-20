namespace MonRAG.Shared.Models;



// POST /api/v1/chatqna  — PostPromptRequest Intel
public record PostPromptMessage(string Role, string Content);

public record PostPromptParameters(
    int? MaxTokens, double? Temperature, bool? Stream);

public record PostPromptRequest
{
    public List<PostPromptMessage> Messages { get; init; } = new();
    public PostPromptParameters? Parameters { get; init; }
}