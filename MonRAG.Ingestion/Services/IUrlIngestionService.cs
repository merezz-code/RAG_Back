using MonRAG.Ingestion.Models;

namespace MonRAG.Ingestion.Services;

public interface IUrlIngestionService
{
    /// <summary>
    /// Enregistre une nouvelle URL source dans PostgreSQL.
    /// Ne lance PAS l'ingestion immédiatement.
    /// </summary>
    Task<IngestionSource> RegisterSourceAsync(string url, string? label = null, int checkIntervalHours = 24);

    /// <summary>
    /// Delta check pour une URL donnée :
    /// 1. Récupère le contenu de l'URL
    /// 2. Calcule SHA-256
    /// 3. Compare avec le hash stocké
    /// 4. Si différent → re-embed + upsert dans Qdrant
    /// 5. Si identique → skip
    /// Retourne true si une ingestion a eu lieu, false si skip.
    /// </summary>
    Task<bool> CheckAndUpdateAsync(IngestionSource source, CancellationToken ct = default);

    /// <summary>
    /// Déclenche manuellement le delta check pour une source par ID.
    /// </summary>
    Task<bool> TriggerCheckAsync(Guid sourceId, CancellationToken ct = default);

    /// <summary>Retourne toutes les sources URL enregistrées.</summary>
    Task<List<IngestionSource>> GetAllSourcesAsync();

    /// <summary>Supprime une source et ses chunks Qdrant associés.</summary>
    Task<bool> DeleteSourceAsync(Guid sourceId, CancellationToken ct = default);

    /// <summary>
    /// Retourne les sources dont NextCheckAt est dépassé.
    /// Utilisé par le scheduler.
    /// </summary>
    Task<List<IngestionSource>> GetDueSourcesAsync(CancellationToken ct = default);
}