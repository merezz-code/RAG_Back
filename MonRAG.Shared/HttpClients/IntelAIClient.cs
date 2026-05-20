using Microsoft.Extensions.Logging;
using MonRAG.Shared.Models;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MonRAG.Shared.HttpClients;

public sealed class IntelAIClient
{
    private readonly HttpClient _embed;
    private readonly HttpClient _retrieve;
    private readonly HttpClient _rerank;
    private readonly ILogger<IntelAIClient> _logger;

    // ✅ SnakeCaseLower pour sérialiser vers Python (query, top_k, etc.)
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    public IntelAIClient(IHttpClientFactory factory, ILogger<IntelAIClient> logger)
    {
        _embed = factory.CreateClient("Embedding");
        _retrieve = factory.CreateClient("Retriever");
        _rerank = factory.CreateClient("Reranker");
        _logger = logger;
    }

    private async Task EnsureSuccessAsync(
        HttpResponseMessage res, string step, CancellationToken ct)
    {
        if (res.IsSuccessStatusCode) return;
        var body = await res.Content.ReadAsStringAsync(ct);
        _logger.LogError("[{Step}] HTTP {Code} — {Body}", step, (int)res.StatusCode, body);
        res.EnsureSuccessStatusCode();
    }

    // ── EMBEDDING ────────────────────────────────────────────────────────────
    public async Task<List<float>> EmbedAsync(string text, CancellationToken ct = default)
    {
        var res = await _embed.PostAsJsonAsync(
            "/v1/embeddings", new PyEmbedRequest(text), JsonOpts, ct);
        await EnsureSuccessAsync(res, "Embed", ct);

        var body = await res.Content.ReadFromJsonAsync<PyEmbedResponse>(JsonOpts, ct)
                   ?? throw new InvalidOperationException("Embedding response null.");

        if (body.Embeddings is null || body.Embeddings.Count == 0)
            throw new InvalidOperationException("Aucun vecteur retourné.");

        _logger.LogDebug("Embed OK — dim={Dim}", body.Embeddings[0].Count);
        return body.Embeddings[0];
    }

    // ── RETRIEVAL ────────────────────────────────────────────────────────────
    public async Task<List<DocumentChunk>> RetrieveAsync(
        string query,
        List<float> embedding,
        string collection = "eurotax_docs",
        int topK = 10,
        CancellationToken ct = default)
    {
        var req = new PyRetrieveRequest(query, embedding, topK, collection);

        var res = await _retrieve.PostAsJsonAsync("/v1/retrieve", req, JsonOpts, ct);
        await EnsureSuccessAsync(res, "Retrieve", ct);

        var body = await res.Content.ReadFromJsonAsync<PyRetrieveResponse>(JsonOpts, ct)
                   ?? throw new InvalidOperationException("Retrieve response null.");

        // ✅ Log pour confirmer que file_name et page_number arrivent bien
        foreach (var d in body.Documents ?? [])
            _logger.LogInformation(
                "Chunk — source={S} fileName={F} page={P} score={Sc}",
                d.Source, d.FileName, d.PageNumber, d.Score);

        return body.Documents ?? [];
    }

    // ── RERANKING ────────────────────────────────────────────────────────────
    public async Task<List<DocumentChunk>> RerankAsync(
        string query,
        List<DocumentChunk> documents,
        int topN = 3,
        CancellationToken ct = default)
    {
        // ✅ On envoie au reranker un DTO plat qui préserve file_name/page_number
        //    Le reranker Python fait {**doc, "rerank_score": ...} donc ces champs
        //    seront dans la réponse et désérialisés dans Metadata
        var req = new PyRerankRequest(
            query,
            documents.Select(d => new PyRerankDoc(
                text: d.Text,
                score: d.Score,
                source: d.FileName,   // ← file_name résolu
                pageNumber: d.PageNumber,
                metadata: d.Metadata
            )).ToList(),
            topN);

        var res = await _rerank.PostAsJsonAsync("/v1/rerank", req, JsonOpts, ct);
        await EnsureSuccessAsync(res, "Rerank", ct);

        var raw = await res.Content.ReadAsStringAsync(ct);
        _logger.LogDebug("Rerank raw response: {Raw}", raw[..Math.Min(500, raw.Length)]);

        var body = JsonSerializer.Deserialize<PyRerankResponse>(raw, JsonOpts)
                   ?? throw new InvalidOperationException("Rerank response null.");

        // ✅ Reconstruire DocumentChunk depuis PyRerankDoc (qui a source = file_name)
        var result = (body.RerankedDocuments ?? []).Select(d => new DocumentChunk(
            Text: d.Text,
            Score: d.RerankScore > 0 ? d.RerankScore : d.Score,
            Source: d.Source,
            Metadata: d.Metadata != null
                ? new Dictionary<string, object>(d.Metadata)
                {
                    ["file_name"] = d.Source,
                    ["page_number"] = (object)d.PageNumber
                }
                : new Dictionary<string, object>
                {
                    ["file_name"] = d.Source,
                    ["page_number"] = (object)d.PageNumber
                }
        )).ToList();

        foreach (var d in result)
            _logger.LogInformation(
                "Reranked — fileName={F} page={P} score={S}",
                d.FileName, d.PageNumber, d.Score);

        return result;
    }
}

// ── DTOs Python ──────────────────────────────────────────────────────────────

file record PyEmbedRequest(string Input);
file record PyEmbedResponse(List<List<float>>? Embeddings, string? Model);

file record PyRetrieveRequest(
    string Query,
    List<float> Embedding,
    int TopK,
    string Collection);

file record PyRetrieveResponse(List<DocumentChunk>? Documents, int Total);

// ✅ DTO plat pour envoyer au reranker — préserve file_name et page_number
file record PyRerankDoc(
    string text,
    float score,
    string source,
    int pageNumber,
    Dictionary<string, object>? metadata = null);

file record PyRerankRequest(
    string Query,
    List<PyRerankDoc> Documents,
    int TopN);

// ✅ Réponse reranker — rerank_score ajouté par Python
file record PyRerankDoc_Response(
    string Text,
    float Score,
    string Source,
    int PageNumber,
    float RerankScore,
    Dictionary<string, object>? Metadata = null);

file record PyRerankResponse(List<PyRerankDoc_Response>? RerankedDocuments);