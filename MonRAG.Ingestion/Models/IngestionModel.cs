// MonRAG.Ingestion/Models/IngestionModels.cs
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace MonRAG.Ingestion.Models;

// ─── Réponse Python :6001 (text_splitter) ────────────────────────────────────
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

    [JsonPropertyName("file_name")]
    public string? FileName { get; set; }

    [JsonPropertyName("page_number")]
    public int PageNumber { get; set; }
}

// ─── Représentation interne d'un chunk après splitting ───────────────────────
public class Chunk
{
    public int Index { get; set; }
    public string Text { get; set; } = string.Empty;
    public string? FileName { get; set; }
    public int StartChar { get; set; }
    public int EndChar { get; set; }
    public string PageContent { get; set; } = string.Empty;
    public ChunkMetadataDto? Metadata { get; set; }   // typé, pas object?
}

// ─── Point Qdrant (uniquement Ingestion qui écrit dans Qdrant) ───────────────
public class QdrantPoint
{
    public Guid Id { get; set; }
    public float[] Vector { get; set; } = Array.Empty<float>();
    public Dictionary<string, object> Payload { get; set; } = new();
}

// ─── Requêtes d'ingestion de liens ───────────────────────────────────────────
public class IngestLinkRequest
{
    [Required]
    [Url(ErrorMessage = "L'URL doit être une adresse http(s) valide")]
    [JsonPropertyName("link")]
    public string Link { get; set; } = string.Empty;

    [JsonPropertyName("userId")]
    public string? UserId { get; set; }
}

public class IngestLinksRequest
{
    [Required]
    [MinLength(1, ErrorMessage = "Au moins un lien requis")]
    [JsonPropertyName("links")]
    public List<string> Links { get; set; } = new();

    [JsonPropertyName("userId")]
    public string? UserId { get; set; }
}
[Table("Sources")]
public class IngestionSource
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Url { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int CheckIntervalHours { get; set; } = 24;
    public DateTime? LastCheckedAt { get; set; }
    public DateTime? LastSuccessAt { get; set; }
    public bool IsActive { get; set; } = true;
    public SourceStatus Status { get; set; } = SourceStatus.Pending;        // enum int existant
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // ← colonnes ajoutées ci-dessus
    public string? LastContentHash { get; set; }
    public DateTime NextCheckAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastIndexedAt { get; set; }
    public int ReindexCount { get; set; } = 0;
    public string? ErrorMessage { get; set; }
    public string? Label { get; set; }
    public bool IsDueForCheck()
    {
        if (!IsActive) return false;
        if (LastCheckedAt is null) return true;

        return DateTime.UtcNow >= LastCheckedAt.Value.AddHours(CheckIntervalHours);
    }
}


public enum SourceStatus
{
    Pending,  // jamais indexé
    Active,   // indexé avec succès
    Error, 
    Checking,
    Skipped,  // en cours de vérification
    Paused    // désactivé manuellement
}

public class IngestionJob
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid SourceId { get; set; }
    public IngestionSource Source { get; set; } = null!;

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }

    public JobStatus Status { get; set; } = JobStatus.Running;

    // === Statistiques delta ===
    /// <summary>Chunks nouveaux ajoutés à Qdrant</summary>
    public int ChunksAdded { get; set; }

    /// <summary>Chunks modifiés (hash différent) → supprimés + ré-indexés</summary>
    public int ChunksUpdated { get; set; }

    /// <summary>Chunks supprimés (n'existent plus dans la source)</summary>
    public int ChunksDeleted { get; set; }

    /// <summary>Chunks inchangés (hash identique → skip)</summary>
    public int ChunksUnchanged { get; set; }

    public string? ErrorMessage { get; set; }

    /// <summary>"manual" | "scheduled"</summary>
    public string TriggerType { get; set; } = "scheduled";

    public TimeSpan? Duration => CompletedAt.HasValue
        ? CompletedAt.Value - StartedAt
        : null;

    public int TotalChunksProcessed =>
        ChunksAdded + ChunksUpdated + ChunksDeleted + ChunksUnchanged;
}

public enum JobStatus
{
    Running,
    Completed,
    Failed
}