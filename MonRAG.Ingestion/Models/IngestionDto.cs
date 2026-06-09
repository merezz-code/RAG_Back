using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace MonRAG.Ingestion.Models;


// ===== REQUESTS =====

public record AddSourceRequest(
    string Url,
    string Name,
    int CheckIntervalHours = 24
);

public record UpdateSourceRequest(
    string? Name,
    int? CheckIntervalHours,
    bool? IsActive
);

// ===== RESPONSES =====

public record SourceDto(
    Guid Id,
    string Url,
    string Name,
    int CheckIntervalHours,
    DateTime? LastCheckedAt,
    DateTime? LastSuccessAt,
    bool IsActive,
    string Status,
    DateTime CreatedAt,
    bool IsDueForCheck
)
{
    public static SourceDto FromModel(IngestionSource s) => new(
        s.Id, s.Url, s.Name, s.CheckIntervalHours,
        s.LastCheckedAt, s.LastSuccessAt,
        s.IsActive, s.Status.ToString(),
        s.CreatedAt, s.IsDueForCheck()
    );
}

public record JobDto(
    Guid Id,
    Guid SourceId,
    DateTime StartedAt,
    DateTime? CompletedAt,
    string Status,
    int ChunksAdded,
    int ChunksUpdated,
    int ChunksDeleted,
    int ChunksUnchanged,
    int TotalChunksProcessed,
    double? DurationSeconds,
    string? ErrorMessage,
    string TriggerType
)
{
    public static JobDto FromModel(IngestionJob j) => new(
        j.Id, j.SourceId,
        j.StartedAt, j.CompletedAt,
        j.Status.ToString(),
        j.ChunksAdded, j.ChunksUpdated, j.ChunksDeleted, j.ChunksUnchanged,
        j.TotalChunksProcessed,
        j.Duration?.TotalSeconds,
        j.ErrorMessage,
        j.TriggerType
    );
}

public record DeltaResult(
    int Added,
    int Updated,
    int Deleted,
    int Unchanged
);

