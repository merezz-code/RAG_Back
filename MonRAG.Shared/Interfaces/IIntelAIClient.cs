using MonRAG.Shared.Models.Intel;

namespace MonRAG.Shared.Interfaces;

public interface IIntelAIClient
{
    Task<float[]> GetEmbeddingsAsync(string text);
    Task<string> GetCompletionAsync(IntelLLMRequest request);
}