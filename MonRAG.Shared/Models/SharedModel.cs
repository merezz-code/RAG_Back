namespace MonRAG.Shared.Models;

public record EmbeddingResponse(
    List<List<float>> Embeddings,
    string Model
);

public record DocumentChunk(
    string Text,
    float Score,
    string Source,
    Dictionary<string, object>? Metadata = null
)
{
    public string FileName =>
        Metadata != null && Metadata.TryGetValue("file_name", out var fn)
            ? ExtractString(fn) ?? Source
            : Source;

    public int PageNumber =>
        Metadata != null && Metadata.TryGetValue("page_number", out var pn)
            ? ExtractInt(pn)
            : 0;

    // ✅ Gère JsonElement ET les types primitifs
    private static string? ExtractString(object? val) => val switch
    {
        null => null,
        string s => s,
        System.Text.Json.JsonElement j => j.ValueKind == System.Text.Json.JsonValueKind.String
                                         ? j.GetString()
                                         : j.ToString(),
        _ => val.ToString()
    };

    private static int ExtractInt(object? val) => val switch
    {
        null => 0,
        int i => i,
        long l => (int)l,
        double d => (int)d,
        System.Text.Json.JsonElement j => j.ValueKind == System.Text.Json.JsonValueKind.Number
                                         ? j.GetInt32()
                                         : 0,
        _ => int.TryParse(val.ToString(), out var r) ? r : 0
    };
}

public record RetrieverResponse(
    List<DocumentChunk> Documents,
    int Total
);

public record RerankerResponse(
    List<DocumentChunk> RerankedDocuments
);

public record ExtractResponse(
    string Text,
    Dictionary<string, object> Metadata
);

public record SplitResponse(
    List<string> Chunks,
    int TotalChunks
);


