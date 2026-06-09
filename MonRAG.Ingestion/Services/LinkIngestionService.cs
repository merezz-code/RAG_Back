// MonRAG.Ingestion/Services/LinkIngestionService.cs
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using System.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MonRAG.Ingestion.Data;
using MonRAG.Ingestion.Models;
using MonRAG.Shared.Models;

namespace MonRAG.Ingestion.Services;

// ── Contrat ──────────────────────────────────────────────────────────────────
public interface ILinkIngestionService
{
    Task<LinkIngestionResult> ProcessLinkAsync(string url, string? userId = null);
    Task<List<DocumentMetadata>> GetAllLinksAsync(string? status = null);
    Task<bool> DeleteLinkAsync(Guid id);
    Task<bool> RetryLinkAsync(Guid id);
}

public record LinkIngestionResult(bool Success, Guid? DocumentId, string? Error);

// ── Implémentation ───────────────────────────────────────────────────────────
public class LinkIngestionService : ILinkIngestionService
{
    private readonly IngestionDbContext _db;
    private readonly IQdrantService _qdrant;
    private readonly HttpClient _splitterClient;
    private readonly HttpClient _embeddingClient;
    private readonly HttpClient _webClient;          // crawl HTML
    private readonly string _collectionName;

    public LinkIngestionService(
        IngestionDbContext db,
        IQdrantService qdrant,
        IHttpClientFactory factory,
        IOptions<QdrantConfig> qdrantConfig)
    {
        _db = db;
        _qdrant = qdrant;
        _splitterClient = factory.CreateClient("TextSplitter");
        _embeddingClient = factory.CreateClient("Embedding");
        _collectionName = qdrantConfig.Value.CollectionName;

        // Client HTTP pour crawler les URLs
        _webClient = factory.CreateClient("WebCrawler");
    }

    // ── Pipeline principal ───────────────────────────────────────────────────
    public async Task<LinkIngestionResult> ProcessLinkAsync(string url, string? userId = null)
    {
        // 1. Validation URL
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return new LinkIngestionResult(false, null, "URL invalide (http/https uniquement)");

        // 2. Déduplication : évite d'indexer deux fois la même URL
        var existing = await _db.Documents
            .FirstOrDefaultAsync(d => d.SourceUrl == url && d.SourceType == "link"
                                       && d.Status == "ingested");
        if (existing != null)
            return new LinkIngestionResult(false, existing.Id,
                $"URL déjà indexée (doc id={existing.Id})");

        // 3. Création enregistrement PostgreSQL
        var doc = new DocumentMetadata
        {
            Id = Guid.NewGuid(),
            SourceType = "link",
            SourceUrl = url,
            FileName = SanitizeUrlToFileName(url),
            OriginalFileName = url,
            ContentType = "text/html",
            Status = "processing",
            UploadDate = DateTime.UtcNow,
            UserId = userId
        };

        _db.Documents.Add(doc);
        await _db.SaveChangesAsync();

        try
        {
            // 4. Téléchargement + extraction texte brut depuis HTML
            var (title, plainText) = await FetchAndExtractAsync(url);
            doc.PageTitle = title;
            doc.FileSize = System.Text.Encoding.UTF8.GetByteCount(plainText);

            if (string.IsNullOrWhiteSpace(plainText))
                throw new Exception("Aucun contenu textuel trouvé sur cette page");

            // 5. Splitting via Python :6001 (même service que les PDF)
            var chunks = await SplitTextAsync(plainText, doc.Id, url);
            doc.ChunksCount = chunks.Count;
            doc.CollectionName = _collectionName;

            // 6. Embedding + upsert Qdrant
            var points = await GenerateQdrantPointsAsync(chunks, doc.Id, url, title ?? url);
            await _qdrant.UpsertPointsAsync(points);

            doc.Status = "ingested";
            return new LinkIngestionResult(true, doc.Id, null);
        }
        catch (Exception ex)
        {
            doc.Status = "error";
            doc.ErrorMessage = ex.Message[..Math.Min(500, ex.Message.Length)];
            Console.WriteLine($"❌ ERREUR LIEN {url}: {ex}");
            return new LinkIngestionResult(false, doc.Id, doc.ErrorMessage);
        }
        finally
        {
            doc.LastUpdated = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }
    }

    // ── Requêtes ─────────────────────────────────────────────────────────────
    public async Task<List<DocumentMetadata>> GetAllLinksAsync(string? status = null)
    {
        var q = _db.Documents.Where(d => d.SourceType == "link");
        if (!string.IsNullOrEmpty(status))
            q = q.Where(d => d.Status == status);
        return await q.OrderByDescending(d => d.UploadDate).ToListAsync();
    }

    public async Task<bool> DeleteLinkAsync(Guid id)
    {
        var doc = await _db.Documents.FindAsync(id);
        if (doc == null || doc.SourceType != "link") return false;

        await _qdrant.DeletePointsByDocumentIdAsync(id);
        _db.Documents.Remove(doc);
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> RetryLinkAsync(Guid id)
    {
        var doc = await _db.Documents.FindAsync(id);
        if (doc == null || doc.SourceType != "link" || string.IsNullOrEmpty(doc.SourceUrl))
            return false;

        // Remet en état "processing" puis relance le pipeline
        doc.Status = "processing";
        doc.ErrorMessage = null;
        doc.LastUpdated = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        _ = Task.Run(() => ProcessLinkAsync(doc.SourceUrl, doc.UserId));
        return true;
    }

    // ── Extraction HTML → texte brut ─────────────────────────────────────────
    private async Task<(string? Title, string PlainText)> FetchAndExtractAsync(string url)
    {
        // User-agent neutre pour éviter les blocages basiques
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("User-Agent",
            "Mozilla/5.0 (compatible; MonRAG-Crawler/1.0; +https://monrag.local)");
        request.Headers.Add("Accept", "text/html,application/xhtml+xml;q=0.9,*/*;q=0.8");

        var response = await _webClient.SendAsync(request);
        response.EnsureSuccessStatusCode();

        var html = await response.Content.ReadAsStringAsync();

        // --- Extraction du titre ---
        var titleMatch = Regex.Match(html,
            @"<title[^>]*>(.*?)</title>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var title = titleMatch.Success
            ? HttpUtility.HtmlDecode(titleMatch.Groups[1].Value.Trim())
            : null;

        // --- Suppression des balises non pertinentes ---
        // Scripts, styles, nav, header, footer, iframes
        var cleaned = Regex.Replace(html,
            @"<(script|style|nav|header|footer|iframe|noscript|aside)[^>]*>.*?</\1>",
            " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);

        // Conversion <br>, <p>, <li>, <div>, <h1-6> en sauts de ligne
        cleaned = Regex.Replace(cleaned,
            @"<(br|p|li|div|h[1-6]|tr|td|th)[^>]*>",
            "\n", RegexOptions.IgnoreCase);

        // Suppression de toutes les balises restantes
        cleaned = Regex.Replace(cleaned, @"<[^>]+>", " ");

        // Décodage des entités HTML (&amp; &nbsp; etc.)
        cleaned = HttpUtility.HtmlDecode(cleaned);

        // Normalisation des espaces / lignes vides
        cleaned = Regex.Replace(cleaned, @"[ \t]+", " ");
        cleaned = Regex.Replace(cleaned, @"\n{3,}", "\n\n");
        cleaned = cleaned.Trim();

        return (title, cleaned);
    }

    // ── Splitting (réutilise Python :6001) ───────────────────────────────────
    private async Task<List<Chunk>> SplitTextAsync(string text, Guid documentId, string sourceUrl)
    {
        var request = new
        {
            text = text,
            filename = sourceUrl,           // utilisé comme source dans les métadonnées
            chunk_size = 500,
            chunk_overlap = 50
        };

        var response = await _splitterClient.PostAsJsonAsync("/v1/split", request);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<SplitResponseDto>();

        return result?.Chunks.Select((c, i) => new Chunk
        {
            Text = c.PageContent,
            PageContent = c.PageContent,
            Index = c.Metadata.ChunkIndex > 0 ? c.Metadata.ChunkIndex : i,
            FileName = c.Metadata.FileName ?? c.Metadata.Source ?? sourceUrl,
            Metadata = c.Metadata
        }).ToList() ?? new List<Chunk>();
    }

    // ── Embedding + construction des points Qdrant ───────────────────────────
    private async Task<List<QdrantPoint>> GenerateQdrantPointsAsync(
        List<Chunk> chunks, Guid documentId, string sourceUrl, string displayName)
    {
        var texts = chunks.Select(c => c.Text).ToList();
        var vectors = await GetEmbeddingsBatchAsync(texts);

        return chunks.Zip(vectors, (chunk, vector) => new QdrantPoint
        {
            Id = Guid.NewGuid(),
            Vector = vector,
            Payload = new Dictionary<string, object>
            {
                ["document_id"] = documentId.ToString(),
                ["chunk_index"] = chunk.Index,
                ["text"] = chunk.Text,
                ["file_name"] = displayName,
                ["source_url"] = sourceUrl,           // ← spécifique liens
                ["source_type"] = "link",              // ← filtrage côté retriever
                ["page_number"] = chunk.Index,
                ["ingestion_date"] = DateTime.UtcNow.ToString("o")
            }
        }).ToList();
    }

    private async Task<List<float[]>> GetEmbeddingsBatchAsync(List<string> texts)
    {
        var response = await _embeddingClient.PostAsJsonAsync(
            "/v1/embeddings", new { input = texts });
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<EmbeddingServiceResponse>()
                     ?? throw new Exception("Réponse embedding vide");
        return result.Embeddings;
    }

    // ── Helpers ──────────────────────────────────────────────────────────────
    private static string SanitizeUrlToFileName(string url)
    {
        // Ex: https://docs.microsoft.com/fr/dotnet → docs.microsoft.com_fr_dotnet
        var clean = Regex.Replace(url, @"^https?://", "");
        clean = Regex.Replace(clean, @"[^\w\-.]", "_");
        return clean[..Math.Min(200, clean.Length)] + ".url";
    }

    private class EmbeddingServiceResponse
    {
        [System.Text.Json.Serialization.JsonPropertyName("embeddings")]
        public List<float[]> Embeddings { get; set; } = new();
    }
}