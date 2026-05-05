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
);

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

public record ChatMessage(string Role, string Content);

public record ChatRequest(
    List<ChatMessage> Messages,
    string Collection = "monrag_documents",
    bool Stream = true,
    string ConversationId = "",
    string UserMessage = ""
);
