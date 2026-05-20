using Microsoft.AspNetCore.Http;
using System.Text.Json.Serialization;

namespace MonRAG.Shared.Models;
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


public class QdrantPoint
{
    public Guid Id { get; set; }
    public float[] Vector { get; set; } = Array.Empty<float>();
    public Dictionary<string, object> Payload { get; set; } = new();
}

public class QdrantConfig
{
    public string Url { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string CollectionName { get; set; } = "eurotax_docs";
    public int VectorSize { get; set; } = 768;
    public string Distance { get; set; } = "Cosine";
}

public class Chunk
{
    public int Index { get; set; }
    public string Text { get; set; } = string.Empty;
    public string? FileName { get; set; }
    public int StartChar { get; set; }
    public int EndChar { get; set; }
    public string PageContent { get; set; } = string.Empty;

    // ✅ Typé au lieu de object?
    public ChunkMetadataDto? Metadata { get; set; }
}
public class UploadRequest
{
    public IFormFile File { get; set; } = null!;
}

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

public class ChunkMetadataDto
{
    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("chunk_index")]
    public int ChunkIndex { get; set; }

    // ✅ Ajouts manquants
    [JsonPropertyName("file_name")]
    public string? FileName { get; set; }

    [JsonPropertyName("page_number")]
    public int PageNumber { get; set; }
}
