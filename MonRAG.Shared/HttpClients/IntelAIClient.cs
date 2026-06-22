// MonRAG.Shared/HttpClients/IntelAIClient.cs
// Client unifié vers tous les microservices Python.
// Nommage des HttpClients : "Embedding", "Retriever", "Reranker",
//   "Guardrails", "LateChunking", "TextExtractor", "TextSplitter"

using Microsoft.Extensions.Logging;
using MonRAG.Shared.HttpClients;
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
    private readonly HttpClient _guardrails;
    private readonly HttpClient _lateChunking;
    private readonly HttpClient _textExtractor;
    private readonly HttpClient _textSplitter;
    private readonly HttpClient _llm;
    private readonly ILogger<IntelAIClient> _logger;

    // snake_case ↔ PascalCase pour les échanges Python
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
        _guardrails = factory.CreateClient("Guardrails");
        _lateChunking = factory.CreateClient("LateChunking");
        _textExtractor = factory.CreateClient("TextExtractor");
        _textSplitter = factory.CreateClient("TextSplitter");
        _llm = factory.CreateClient("LLM");          // ← nouveau
        _logger = logger;
    }

    // ── Nouvelle méthode GenerateAsync ────────────────────────────────────────────// Signature étendue
    public async Task<string> GenerateAsync(
        string question,
        string context,
        List<ConversationTurn> history,
        PipelineSettings cfg,          // ← nouveau paramètre
        CancellationToken ct = default)
    {
        var req = new PyLLMRequest(
            Question: question,
            Context: context,
            History: history.TakeLast(5)
                                .SelectMany(t => new PyLLMMessage[]
                                {
                                new("user",      t.Question),
                                new("assistant", t.Answer),
                                }).ToList(),
            Temperature: cfg.Temperature,
            MaxNewTokens: cfg.MaxNewTokens,
            TopP: cfg.TopP,
            RepetitionPenalty: cfg.RepetitionPenalty
        );

        var res = await _llm.PostAsJsonAsync("/v1/generate", req, JsonOpts, ct);
        await EnsureSuccessAsync(res, "LLM", ct);

        var body = await res.Content.ReadFromJsonAsync<PyLLMResponse>(JsonOpts, ct)
                   ?? throw new InvalidOperationException("LLM response null.");

        _logger.LogInformation("LLM OK — answer={Length} chars", body.Answer.Length);
        return body.Answer;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private async Task EnsureSuccessAsync(
        HttpResponseMessage res, string step, CancellationToken ct)
    {
        if (res.IsSuccessStatusCode) return;
        var body = await res.Content.ReadAsStringAsync(ct);
        _logger.LogError("[{Step}] HTTP {Code} — {Body}", step, (int)res.StatusCode, body);
        res.EnsureSuccessStatusCode();
    }

    // ═════════════════════════════════════════════════════════════════════════
    // CHAT PIPELINE
    // ═════════════════════════════════════════════════════════════════════════

    // ── 1. GUARDRAILS ─────────────────────────────────────────────────────────

    /// <summary>
    /// Vérifie l'input ou l'output selon <paramref name="checkType"/>
    /// ("input" | "output" | "both").
    /// Lève <see cref="GuardrailBlockedException"/> si le texte est bloqué.
    /// </summary>
    public async Task<GuardrailResult> CheckGuardrailAsync(
     string text,
     string checkType,
     Dictionary<string, JsonElement> scannerParams,
     CancellationToken ct = default)
    {
        var req = new PyGuardrailRequest(
            text,
            checkType,
            scannerParams
        );

        var res = await _guardrails.PostAsJsonAsync("/v1/guardrail/check", req, JsonOpts, ct);
        await EnsureSuccessAsync(res, $"Guardrail/{checkType}", ct);

        var body = await res.Content.ReadFromJsonAsync<PyGuardrailResponse>(JsonOpts, ct)
                   ?? throw new InvalidOperationException("Guardrail response null.");

        _logger.LogInformation(
            "Guardrail [{Type}] → safe={Safe} scanner={Scanner}",
            checkType, body.IsSafe, body.TriggeredScanner ?? "-");

        return new GuardrailResult(
            IsSafe: body.IsSafe,
            Reason: body.Reason,
            TriggeredScanner: body.TriggeredScanner);
    }

    // ── 2. EMBEDDING ──────────────────────────────────────────────────────────

    /// <summary>Retourne le vecteur d'un texte unique (utilisé en phase RAG).</summary>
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

    /// <summary>Retourne les vecteurs d'une liste de textes (utilisé en ingestion).</summary>
    public async Task<List<List<float>>> EmbedBatchAsync(
        List<string> texts, CancellationToken ct = default)
    {
        var res = await _embed.PostAsJsonAsync(
            "/v1/embeddings", new PyEmbedBatchRequest(texts), JsonOpts, ct);

        var body = await res.Content.ReadFromJsonAsync<PyEmbedResponse>(JsonOpts, ct)
                   ?? throw new InvalidOperationException("Embedding batch response null.");

        _logger.LogDebug("EmbedBatch OK — {N} vecteurs", body.Embeddings?.Count ?? 0);
        return body.Embeddings ?? [];
    }

    // ── 3. RETRIEVAL ──────────────────────────────────────────────────────────

    public async Task<List<DocumentChunk>> RetrieveAsync(
        string query,
        List<float> embedding,
        string collection,
        int topK,
        CancellationToken ct = default)
    {
        var req = new PyRetrieveRequest(query, embedding, topK, collection);
        var res = await _retrieve.PostAsJsonAsync("/v1/retrieve", req, JsonOpts, ct);
        await EnsureSuccessAsync(res, "Retrieve", ct);

        var body = await res.Content.ReadFromJsonAsync<PyRetrieveResponse>(JsonOpts, ct)
                   ?? throw new InvalidOperationException("Retrieve response null.");

        foreach (var d in body.Documents ?? [])
            _logger.LogInformation(
                "Chunk — source={S} fileName={F} page={P} score={Sc:F3}",
                d.Source, d.FileName, d.PageNumber, d.Score);

        return body.Documents ?? [];
    }

    // ── 4. RERANKING ──────────────────────────────────────────────────────────

    public async Task<List<DocumentChunk>> RerankAsync(
        string query,
        List<DocumentChunk> documents,
        int topN,
        CancellationToken ct = default)
    {
        var req = new PyRerankRequest(
            query,
            documents.Select(d => new PyRerankDoc(
                text: d.Text,
                score: d.Score,
                source: d.FileName,
                pageNumber: d.PageNumber,
                metadata: d.Metadata
            )).ToList(),
            topN);

        var res = await _rerank.PostAsJsonAsync("/v1/rerank", req, JsonOpts, ct);
        await EnsureSuccessAsync(res, "Rerank", ct);

        var raw = await res.Content.ReadAsStringAsync(ct);
        _logger.LogDebug("Rerank raw: {Raw}", raw[..Math.Min(500, raw.Length)]);

        var body = JsonSerializer.Deserialize<PyRerankResponse>(raw, JsonOpts)
                   ?? throw new InvalidOperationException("Rerank response null.");

        var result = (body.RerankedDocuments ?? []).Select(d => new DocumentChunk(
            Text: d.Text,
            Score: d.RerankScore > 0 ? d.RerankScore : d.Score,
            Source: d.Source,
            Metadata: d.Metadata != null
                ? new Dictionary<string, object>(d.Metadata)
                { ["file_name"] = d.Source, ["page_number"] = (object)d.PageNumber }
                : new Dictionary<string, object>
                { ["file_name"] = d.Source, ["page_number"] = (object)d.PageNumber }
        )).ToList();

        foreach (var d in result)
            _logger.LogInformation(
                "Reranked — fileName={F} page={P} score={S:F3}",
                d.FileName, d.PageNumber, d.Score);

        return result;
    }

    // ═════════════════════════════════════════════════════════════════════════
    // INGESTION PIPELINE
    // ═════════════════════════════════════════════════════════════════════════

    // ── 5. TEXT EXTRACTOR ─────────────────────────────────────────────────────

    /// <summary>
    /// Envoie un fichier PDF/DOCX en multipart au service TextExtractor (:6000).
    /// Retourne le texte brut extrait et le nombre de pages.
    /// </summary>
    public async Task<ExtractedDocument> ExtractTextAsync(
        Stream fileStream,
        string fileName,
        CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        using var sc = new StreamContent(fileStream);
        form.Add(sc, "file", fileName);

        var res = await _textExtractor.PostAsync("/v1/extract", form, ct);
        await EnsureSuccessAsync(res, "TextExtract", ct);

        var body = await res.Content.ReadFromJsonAsync<PyExtractResponse>(JsonOpts, ct)
                   ?? throw new InvalidOperationException("Extract response null.");

        _logger.LogInformation(
            "TextExtract OK — {F} pages={P} chars={C}",
            fileName, body.Pages, body.Text.Length);

        return new ExtractedDocument(body.Filename, body.Text, body.Pages, body.FileType);
    }

    // ── 6. TEXT SPLITTER ──────────────────────────────────────────────────────

    /// <summary>
    /// Découpe le texte en chunks via le service TextSplitter (:6001).
    /// chunk_size et chunk_overlap sont lus par le service depuis Admin.
    /// </summary>
    public async Task<List<TextChunk>> SplitTextAsync(
     string text,
     string filename,
     int? chunkSize = null,
     int? chunkOverlap = null,
     CancellationToken ct = default)
    {
        // ✅ Extraire l'extension du filename
        var fileType = Path.GetExtension(filename).TrimStart('.').ToLower();

        var req = new PyTextSplitRequest(
            Text: text,
            Filename: filename,
            ChunkSize: chunkSize,
            ChunkOverlap: chunkOverlap,
            FileType: fileType);   // ← ajout

        var res = await _textSplitter.PostAsJsonAsync("/v1/split", req, JsonOpts, ct);
        await EnsureSuccessAsync(res, "TextSplit", ct);

        var body = await res.Content.ReadFromJsonAsync<PySplitResponse>(JsonOpts, ct)
                   ?? throw new InvalidOperationException("Split response null.");

        _logger.LogInformation(
            "TextSplit OK — {F} [{Type}] → {N} chunks", filename, fileType, body.TotalChunks);

        return (body.Chunks ?? []).Select((c, i) => new TextChunk(
            Content: c.PageContent,
            Source: filename,
            ChunkIndex: c.Metadata?.TryGetValue("chunk_index", out var ci) == true
                && ci is JsonElement je && je.TryGetInt32(out var idx) ? idx : i
        )).ToList();
    }


    // ── 7. LATE CHUNKING ──────────────────────────────────────────────────────

    /// <summary>
    /// Appelle le service LateChunking (:6007) : découpe + enrichissement
    /// contextuel + embedding en une seule passe.
    /// Retourne des chunks déjà vectorisés prêts pour Qdrant.
    /// </summary>
    public async Task<List<LateChunkResult>> LateChunkAsync(
        string text,
        string filename,
        int? chunkSize = null,
        int? chunkOverlap = null,
        CancellationToken ct = default)
    {
        // ✅ SplitTextAsync reçoit le filename donc détecte file_type automatiquement
        var splits = await SplitTextAsync(text, filename, chunkSize, chunkOverlap, ct);

        if (splits.Count == 0)
            throw new InvalidOperationException("Aucun chunk après splitting.");

        var req = new PyLateChunkRequest(
            Chunks: splits.Select(s => s.Content).ToList(),
            Filename: filename);

        var res = await _lateChunking.PostAsJsonAsync("/v1/late_chunk", req, JsonOpts, ct);
        await EnsureSuccessAsync(res, "LateChunk", ct);

        var body = await res.Content.ReadFromJsonAsync<PyLateChunkResponse>(JsonOpts, ct)
                   ?? throw new InvalidOperationException("LateChunk response null.");

        _logger.LogInformation(
            "LateChunk OK — {F} → {N} chunks vectorisés", filename, body.TotalChunks);

        return (body.Chunks ?? []).Select(c => new LateChunkResult(
            Text: c.Text,
            Source: c.Source,
            ChunkIndex: c.ChunkIndex,
            Embedding: c.Embedding
        )).ToList();
    }
}

    // ═════════════════════════════════════════════════════════════════════════════
    // Modèles partagés retournés aux services .NET consommateurs
    // ═════════════════════════════════════════════════════════════════════════════

    public record GuardrailResult(bool IsSafe, string? Reason, string? TriggeredScanner);

    public record ExtractedDocument(string Filename, string Text, int Pages, string FileType);

    public record TextChunk(string Content, string Source, int ChunkIndex);

    public record LateChunkResult(
        string Text, string Source, int ChunkIndex, List<float> Embedding);


// ═════════════════════════════════════════════════════════════════════════════
// DTOs internes (file-scoped)
// ═════════════════════════════════════════════════════════════════════════════

// ─ Guardrails ─

file record PyGuardrailResponse(
    bool IsSafe, string OriginalText, string? FilteredText,
    string? Reason, string CheckType, string? TriggeredScanner);

// ─ Embedding ─
file record PyEmbedRequest(string Input);

file record PyEmbedBatchRequest([property: JsonPropertyName("input")] List<string> Input);
file record PyEmbedResponse(List<List<float>>? Embeddings, string? Model);

// ─ Retrieval ─
file record PyRetrieveRequest(string Query, List<float> Embedding, int TopK, string Collection);
file record PyRetrieveResponse(List<DocumentChunk>? Documents, int Total);

// ─ Reranking ─
file record PyRerankDoc(
    string text, float score, string source, int pageNumber,
    Dictionary<string, object>? metadata = null);
file record PyRerankRequest(string Query, List<PyRerankDoc> Documents, int TopN);
file record PyRerankDoc_Response(
    string Text, float Score, string Source, int PageNumber,
    float RerankScore, Dictionary<string, object>? Metadata = null);
file record PyRerankResponse(List<PyRerankDoc_Response>? RerankedDocuments);

// ─ TextExtractor ─
file record PyExtractResponse(string Filename, string Text, int Pages, string FileType);

// ─ TextSplitter ─
file record PyTextSplitRequest(
    string Text, string Filename = "document",
    int? ChunkSize = null, int? ChunkOverlap = null,
    string? FileType = null);
file record PyChunkDocument(
    string PageContent, Dictionary<string, object?>? Metadata);
file record PySplitResponse(
    List<PyChunkDocument>? Chunks, int TotalChunks, string Filename);

// ─ LateChunking ─
file record PyLateChunkRequest(
    List<string> Chunks, string Filename = "document");
file record PyLateChunkItem(
    string Text, string Source, int ChunkIndex,
    List<float> Embedding, bool ContextAware = true);
file record PyLateChunkResponse(
    List<PyLateChunkItem>? Chunks, int TotalChunks,
    string Filename, string Model);
file record PyGuardrailRequest(
    string Text,
    string CheckType,
    Dictionary<string, JsonElement>? ScannerParams
);
// ─ LLM ─
file record PyLLMMessage(string Role, string Content);

file record PyLLMRequest(
    string Question,
    string Context,
    List<PyLLMMessage> History,
    double? Temperature = null,
    int? MaxNewTokens = null,
    double? TopP = null,
    double? RepetitionPenalty = null,
     string? SystemPromptTemplate = null,  // ← ajouter
    string? UserPromptTemplate = null
);
file record PyLLMResponse(string Answer);
