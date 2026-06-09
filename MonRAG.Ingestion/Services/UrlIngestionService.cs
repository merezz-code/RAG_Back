using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MonRAG.Ingestion.Data;
using MonRAG.Ingestion.Models;
using MonRAG.Shared.Models;

namespace MonRAG.Ingestion.Services;

/// <summary>
/// Gère l'ingestion delta pour les sources URL.
/// N'interfère PAS avec IngestionService (documents uploadés).
/// 
/// Flow delta :
///   1. HTTP GET → contenu brut de l'URL
///   2. SHA-256 du contenu
///   3. Comparaison avec LastContentHash en DB
///   4a. Hash identique  → mise à jour LastCheckedAt + status=skipped, rien d'autre
///   4b. Hash différent  → suppression anciens chunks Qdrant + re-pipeline complet
///   5. Mise à jour DB (hash + timestamps)
/// </summary>
public class UrlIngestionService : IUrlIngestionService
{
    private readonly IngestionDbContext _db;
    private readonly IQdrantService _qdrant;
    private readonly HttpClient _extractorClient;
    private readonly HttpClient _splitterClient;
    private readonly HttpClient _embeddingClient;
    private readonly HttpClient _crawlerClient;       // client générique pour fetcher les URLs
    private readonly string _collectionName;
    private readonly ILogger<UrlIngestionService> _logger;

    public UrlIngestionService(
        IngestionDbContext db,
        IQdrantService qdrant,
        IHttpClientFactory httpClientFactory,
        IOptions<QdrantConfig> qdrantConfig,
        ILogger<UrlIngestionService> logger)
    {
        _db = db;
        _qdrant = qdrant;
        _extractorClient = httpClientFactory.CreateClient("TextExtractor");
        _splitterClient = httpClientFactory.CreateClient("TextSplitter");
        _embeddingClient = httpClientFactory.CreateClient("Embedding");
        _crawlerClient = httpClientFactory.CreateClient("Crawler");
        _collectionName = qdrantConfig.Value.CollectionName;
        _logger = logger;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // REGISTER
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<IngestionSource> RegisterSourceAsync(
        string url, string? label = null, int checkIntervalHours = 24)
    {
        // Idempotent : si l'URL existe déjà, on la retourne
        var existing = await _db.IngestionSources.FirstOrDefaultAsync(s => s.Url == url);
        if (existing != null)
        {
            _logger.LogInformation("Source URL déjà enregistrée : {Url}", url);
            return existing;
        }

        var source = new IngestionSource
        {
            Url = url,
            Label = label,
            CheckIntervalHours = checkIntervalHours,
            NextCheckAt = DateTime.UtcNow,   // vérification immédiate au prochain cycle
            Status = SourceStatus.Pending
        };

        _db.IngestionSources.Add(source);
        await _db.SaveChangesAsync();

        _logger.LogInformation("Nouvelle source URL enregistrée : {Url} (interval={H}h)", url, checkIntervalHours);
        return source;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // DELTA CHECK (cœur du système)
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<bool> CheckAndUpdateAsync(IngestionSource source, CancellationToken ct = default)
    {
        _logger.LogInformation("🔍 Delta check → {Url}", source.Url);

        source.Status = SourceStatus.Checking;
        source.LastCheckedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        try
        {
            // ── 1. Fetch du contenu de l'URL ─────────────────────────────────
            string rawContent = await FetchUrlContentAsync(source.Url, ct);

            // ── 2. Hash SHA-256 ───────────────────────────────────────────────
            string newHash = ComputeSha256(rawContent);

            // ── 3. Comparaison hash ───────────────────────────────────────────
            if (source.LastContentHash == newHash)
            {
                _logger.LogInformation("✅ Contenu inchangé pour {Url} → skip", source.Url);

                source.Status = SourceStatus.Skipped;
                source.NextCheckAt = DateTime.UtcNow.AddHours(source.CheckIntervalHours);
                await _db.SaveChangesAsync(ct);
                return false;   // ← rien à faire
            }

            _logger.LogInformation(
                "🔄 Contenu modifié pour {Url} (old={Old}, new={New}) → re-ingestion",
                source.Url,
                source.LastContentHash?[..8] ?? "null",
                newHash[..8]);

            // ── 4. Suppression des anciens chunks Qdrant ──────────────────────
            await DeleteUrlChunksFromQdrantAsync(source.Url, ct);

            // ── 5. Pipeline : extract → split → embed → upsert ───────────────
            string extractedText = await ExtractTextFromUrlAsync(source.Url, rawContent, ct);
            var chunks = await SplitTextAsync(extractedText, source.Url, ct);
            var points = await BuildQdrantPointsAsync(chunks, source.Url, newHash, ct);
            await _qdrant.UpsertPointsAsync(points, ct);

            // ── 6. Mise à jour DB ─────────────────────────────────────────────
            source.LastContentHash = newHash;
            source.LastIndexedAt = DateTime.UtcNow;
            source.ReindexCount++;
            source.Status = SourceStatus.Active;
            source.NextCheckAt = DateTime.UtcNow.AddHours(source.CheckIntervalHours);
            source.ErrorMessage = null;
            await _db.SaveChangesAsync(ct);

            _logger.LogInformation(
                "✅ Re-ingestion OK pour {Url} — {Count} chunks indexés (reindex #{N})",
                source.Url, points.Count, source.ReindexCount);

            return true;   // ingestion effectuée
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "❌ Erreur delta check pour {Url}", source.Url);

            source.Status = SourceStatus.Error;
            source.ErrorMessage = ex.Message[..Math.Min(1000, ex.Message.Length)];
            source.NextCheckAt = DateTime.UtcNow.AddHours(source.CheckIntervalHours);
            await _db.SaveChangesAsync(ct);
            return false;
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // TRIGGER MANUEL
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<bool> TriggerCheckAsync(Guid sourceId, CancellationToken ct = default)
    {
        var source = await _db.IngestionSources.FindAsync(new object[] { sourceId }, ct);
        if (source == null) return false;

        // Force le check même si NextCheckAt n'est pas dépassé
        source.NextCheckAt = DateTime.UtcNow.AddMinutes(-1);
        await _db.SaveChangesAsync(ct);

        return await CheckAndUpdateAsync(source, ct);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // QUERIES
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<List<IngestionSource>> GetAllSourcesAsync()
        => await _db.IngestionSources.OrderByDescending(s => s.CreatedAt).ToListAsync();

    public async Task<List<IngestionSource>> GetDueSourcesAsync(CancellationToken ct = default)
        => await _db.IngestionSources   
            .Where(s => s.NextCheckAt <= DateTime.UtcNow && s.Status != SourceStatus.Checking)
            .ToListAsync(ct);

    public async Task<bool> DeleteSourceAsync(Guid sourceId, CancellationToken ct = default)
    {
        var source = await _db.IngestionSources.FindAsync(new object[] { sourceId }, ct);
        if (source == null) return false;

        // Supprime les chunks Qdrant liés à cette URL
        await DeleteUrlChunksFromQdrantAsync(source.Url, ct);

        _db.IngestionSources.Remove(source);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation("🗑️ Source URL supprimée : {Url}", source.Url);
        return true;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // PRIVATE HELPERS
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Récupère le contenu brut d'une URL via HTTP GET.
    /// On utilise le contenu brut (HTML/texte) pour le hash — avant toute extraction.
    /// </summary>
    private async Task<string> FetchUrlContentAsync(string url, CancellationToken ct)
    {
        var response = await _crawlerClient.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    /// <summary>
    /// Envoie le contenu brut au microservice Python text_extractor (:6000)
    /// en passant l'URL comme source (pas de fichier binaire ici).
    /// </summary>
    private async Task<string> ExtractTextFromUrlAsync(
        string url, string rawContent, CancellationToken ct)
    {
        var request = new { url = url, content = rawContent };
      
        var  response = await _extractorClient.PostAsJsonAsync("/v1/extract-url", request, ct);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning(
                "TextExtractor /extract-url a échoué ({Code}), fallback rawContent",
                (int)response.StatusCode);
            // Fallback simple : strip HTML basique sans BeautifulSoup
            return StripHtmlFallback(rawContent);
        }

        var result = await response.Content.ReadFromJsonAsync<ExtractResponse>(cancellationToken: ct);
        return result?.Text ?? rawContent;
    }

    private async Task<List<UrlChunk>> SplitTextAsync(
        string text, string sourceUrl, CancellationToken ct)
    {
        var request = new
        {
            text = text,
            filename = sourceUrl,   // source_url comme identifiant
            chunk_size = 500,
            chunk_overlap = 50
        };

        var response = await _splitterClient.PostAsJsonAsync("/v1/split", request, ct);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<SplitResponseDto>(cancellationToken: ct);

        return (result?.Chunks ?? []).Select((c, i) => new UrlChunk
        {
            Text = c.PageContent,
            Index = c.Metadata.ChunkIndex > 0 ? c.Metadata.ChunkIndex : i
        }).ToList();
    }

    private async Task<List<QdrantPoint>> BuildQdrantPointsAsync(
        List<UrlChunk> chunks, string sourceUrl, string contentHash, CancellationToken ct)
    {
        var texts = chunks.Select(c => c.Text).ToList();
        var vectors = await GetEmbeddingsBatchAsync(texts, ct);

        return chunks.Zip(vectors, (chunk, vector) => new QdrantPoint
        {
            Id = Guid.NewGuid(),
            Vector = vector,
            Payload = new Dictionary<string, object>
            {
                ["source_url"] = sourceUrl,
                ["chunk_text"] = chunk.Text,
                ["content_hash"] = contentHash,   // ← fingerprint pour le delta
                ["last_indexed"] = DateTime.UtcNow.ToString("o"),
                ["chunk_index"] = chunk.Index,
                ["source_type"] = "url"           // distingue des docs PDF
            }
        }).ToList();
    }

    private async Task<List<float[]>> GetEmbeddingsBatchAsync(
        List<string> texts, CancellationToken ct)
    {
        var response = await _embeddingClient.PostAsJsonAsync(
            "/v1/embeddings", new { input = texts }, ct);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<EmbeddingServiceResponse>(
            cancellationToken: ct)
            ?? throw new InvalidOperationException("Réponse embedding vide");

        return result.Embeddings;
    }

    /// <summary>
    /// Supprime dans Qdrant tous les points dont source_url = url.
    /// Utilise le filtre payload (index créé au démarrage dans QdrantService).
    /// </summary>
    private async Task DeleteUrlChunksFromQdrantAsync(string url, CancellationToken ct)
    {
        await _qdrant.DeletePointsBySourceUrlAsync(url, ct);
    }

    private static string ComputeSha256(string content)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    // ── DTOs internes ─────────────────────────────────────────────────────────

    private record ExtractResponse(string Text, object? Metadata = null);

    private class UrlChunk
    {
        public string Text { get; set; } = string.Empty;
        public int Index { get; set; }
    }

    private class EmbeddingServiceResponse
    {
        [JsonPropertyName("embeddings")]
        public List<float[]> Embeddings { get; set; } = [];

        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;
    }

    // Réutilise SplitResponseDto de MonRAG.Ingestion.Models
    private class SplitResponseDto
    {
        [JsonPropertyName("chunks")]
        public List<ChunkDto> Chunks { get; set; } = [];
    }

    private class ChunkDto
    {
        [JsonPropertyName("page_content")]
        public string PageContent { get; set; } = string.Empty;

        [JsonPropertyName("metadata")]
        public ChunkMetadataDto Metadata { get; set; } = new();
    }

    private class ChunkMetadataDto
    {
        [JsonPropertyName("chunk_index")]
        public int ChunkIndex { get; set; }
    }
    private static string StripHtmlFallback(string html)
    {
        // Regex basique pour éviter la dépendance HtmlAgilityPack
        var noTags = System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", " ");
        var decoded = System.Net.WebUtility.HtmlDecode(noTags);
        return System.Text.RegularExpressions.Regex.Replace(decoded, @"\s{2,}", " ").Trim();
    }
}