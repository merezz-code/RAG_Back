using MonRAG.Shared.Interfaces;
using MonRAG.Shared.Models;
using MonRAG.Shared.Models.Intel;
using System.Net.Http.Json;

namespace MonRAG.Shared.HttpClients;

public class IntelAIClient : IIntelAIClient
{
    private readonly IHttpClientFactory _httpClientFactory;

    // ─── Fix : Constructeur avec IHttpClientFactory ──
    public IntelAIClient(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    public async Task<List<float>> EmbedAsync(string text)
    {
        var client = _httpClientFactory.CreateClient("embeddings");
        var response = await client.PostAsJsonAsync("/v1/embeddings", new { input = text });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<EmbeddingResponse>();
        return result!.Embeddings[0];
    }

    public async Task<List<DocumentChunk>> RetrieveAsync(
        string query, List<float> embedding, int topK = 10)
    {
        var client = _httpClientFactory.CreateClient("retriever");
        var response = await client.PostAsJsonAsync("/v1/retrieve", new
        {
            query,
            embedding,
            top_k = topK,
            collection = "monrag_documents"
        });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<RetrieverResponse>();
        return result!.Documents;
    }

    public async Task<List<DocumentChunk>> RerankAsync(
        string query, List<DocumentChunk> documents, int topN = 3)
    {
        var client = _httpClientFactory.CreateClient("reranker");
        var response = await client.PostAsJsonAsync("/v1/rerank", new
        {
            query,
            documents,
            top_n = topN
        });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<RerankerResponse>();
        return result!.RerankedDocuments;
    }

    public async Task<string> ExtractTextAsync(Stream fileStream, string fileName)
    {
        var client = _httpClientFactory.CreateClient("extractor");
        using var content = new MultipartFormDataContent();
        content.Add(new StreamContent(fileStream), "file", fileName);
        var response = await client.PostAsync("/v1/extract", content);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ExtractResponse>();
        return result!.Text;
    }

    public async Task<List<string>> SplitTextAsync(
        string text, int chunkSize = 512, int overlap = 50)
    {
        var client = _httpClientFactory.CreateClient("splitter");
        var response = await client.PostAsJsonAsync("/v1/split", new
        {
            text,
            chunk_size = chunkSize,
            chunk_overlap = overlap
        });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<SplitResponse>();
        return result!.Chunks;
    }

    public Task<float[]> GetEmbeddingsAsync(string text)
    {
        throw new NotImplementedException();
    }

    public Task<string> GetCompletionAsync(IntelLLMRequest request)
    {
        throw new NotImplementedException();
    }
}