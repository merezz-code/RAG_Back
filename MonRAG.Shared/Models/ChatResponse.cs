namespace MonRAG.Shared.Models;

public class IntelChatResponse
{
    public string Id { get; set; } = string.Empty;
    public string Choices { get; set; } = string.Empty; 
    public DateTime Created { get; set; }
}