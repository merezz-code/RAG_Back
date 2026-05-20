
using System.Text.Json.Serialization;

namespace MonRAG.Ingestion.Models;

public class SplitResponseDto
{
    [JsonPropertyName("chunks")]
    public List<ChunkDto> Chunks { get; set; } = new();

    [JsonPropertyName("total_chunks")]
    public int TotalChunks { get; set; }

    [JsonPropertyName("filename")]
    public string Filename { get; set; } = string.Empty;
}
public class ChunkDto
{
    [JsonPropertyName("page_content")]
    public string PageContent { get; set; } = string.Empty;

    [JsonPropertyName("metadata")]
    public ChunkMetadataDto Metadata { get; set; } = new();
}
public class Chunk
{
    public int Index { get; set; }
    public string Text { get; set; } = string.Empty;
    public string? FileName { get; set; }
    public int StartChar { get; set; }
    public int EndChar { get; set; }
    public string PageContent { get; set; } = string.Empty;  // add default
    public object? Metadata { get; set; }                    // make nullable
}
public class QdrantPoint
{
    public Guid Id { get; set; }
    public float[] Vector { get; set; } = Array.Empty<float>();
    public Dictionary<string, object> Payload { get; set; } = new();
}
public class DocumentMetadata
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string FileName { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public string Status { get; set; } = "pending"; // pending, processing, ingested, error, canceled
    public DateTime UploadDate { get; set; } = DateTime.UtcNow;
    public DateTime? LastUpdated { get; set; }
    public string? ErrorMessage { get; set; }
    public int ChunksCount { get; set; } = 0;
    public string? CollectionName { get; set; }
    public string? UserId { get; set; }
}
public class ChunkMetadataDto
{
    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("chunk_index")]
    public int ChunkIndex { get; set; }
}

