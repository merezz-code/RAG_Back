namespace MonRAG.Shared.Models.Intel;

public class IntelEmbeddingRequest
{
    public string Input { get; set; } = string.Empty;
}

public class IntelLLMRequest
{
    public string Model { get; set; } = "llama3";
    public List<IntelMessage> Messages { get; set; } = new();
}

public class IntelMessage
{
    public string Role { get; set; } = "user"; // user, assistant, system
    public string Content { get; set; } = string.Empty;
}