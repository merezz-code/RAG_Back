// MonRAG.Shared/Models/SharedModels.cs
using Microsoft.AspNetCore.Http;

namespace MonRAG.Shared.Models;

public class DocumentMetadata
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string FileName { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public string Status { get; set; } = "pending";
    public DateTime UploadDate { get; set; } = DateTime.UtcNow;
    public DateTime? LastUpdated { get; set; }
    public string? ErrorMessage { get; set; }
    public int ChunksCount { get; set; } = 0;
    public string? CollectionName { get; set; }
    public string? UserId { get; set; }
    public string SourceType { get; set; } = "file";   // "file" | "link"
    public string? SourceUrl { get; set; }
    public string? PageTitle { get; set; }
}

public class QdrantConfig
{
    public string Url { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string CollectionName { get; set; } = "eurotax_docs";
    public int VectorSize { get; set; } = 768;
    public string Distance { get; set; } = "Cosine";
}

public class UploadRequest
{
    public IFormFile File { get; set; } = null!;
}