using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MonRAG.Ingestion.Data;           // ton DbContext
using MonRAG.Shared.Models;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
    using System.Text.Json;
using MonRAG.Ingestion.Models;        // SplitResponseDto, Chunk, QdrantPoint

namespace MonRAG.Ingestion.Services;

public interface IIngestionService
{
    Task<bool> ProcessDocumentAsync(IFormFile file, string? userId = null);
    Task<List<DocumentMetadata>> GetAllFilesAsync(string? status = null);
    Task<bool> RetryDocumentAsync(Guid documentId);
    Task<bool> DeleteDocumentAsync(Guid id);
    Task<DocumentMetadata?> GetDocumentByIdAsync(Guid id);
}

public class IngestionService : IIngestionService
{
    private readonly IngestionDbContext _dbContext;
    private readonly IQdrantService _qdrantService;
    private readonly HttpClient _extractorClient;   // Python :6000
    private readonly HttpClient _splitterClient;    // Python :6001
    private readonly HttpClient _embeddingClient;   // Python :6002
    private readonly string _collectionName;

    public IngestionService(
        IngestionDbContext dbContext,
        IQdrantService qdrantService,
        IHttpClientFactory httpClientFactory,
        IOptions<QdrantConfig> qdrantConfig,
        IConfiguration configuration)
    {
        _dbContext = dbContext;
        _qdrantService = qdrantService;

        _extractorClient = httpClientFactory.CreateClient("TextExtractor");
        _splitterClient = httpClientFactory.CreateClient("TextSplitter");
        _embeddingClient = httpClientFactory.CreateClient("Embedding");
        _collectionName = qdrantConfig.Value.CollectionName;
    }

    public async Task<bool> ProcessDocumentAsync(IFormFile file, string? userId = null)
    {
        if (file == null || file.Length == 0)
            throw new ArgumentException("Fichier invalide");

        var document = new DocumentMetadata
        {
            Id = Guid.NewGuid(),
            OriginalFileName = file.FileName,
            FileName = $"{Guid.NewGuid()}_{file.FileName}",
            FileSize = file.Length,
            ContentType = file.ContentType ?? "application/octet-stream",
            Status = "processing",
            UploadDate = DateTime.UtcNow,
            UserId = userId
        };

        _dbContext.Documents.Add(document);
        await _dbContext.SaveChangesAsync();

        try
        {
            // 1. Extraction du texte via Python
            string extractedText = await ExtractTextFromFileAsync(file);

            // 2. Splitting en chunks
            var chunks = await SplitTextAsync(extractedText, document.Id);
           
            
            document.ChunksCount = chunks.Count;  // ← ici, avant l'upsert
            document.CollectionName = _collectionName;

            var points = await GenerateQdrantPointsAsync(chunks, document.Id, document.OriginalFileName);
            await _qdrantService.UpsertPointsAsync(points);

            document.Status = "ingested";
            


        }
        catch (Exception ex)
        {
            document.Status = "error";
            document.ErrorMessage = ex.Message.Substring(0, Math.Min(500, ex.Message.Length));
            Console.WriteLine($"❌ ERREUR PIPELINE: {ex}");  
            
        }
        finally
        {
            document.LastUpdated = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync();
        }

        return true;
    }

    private async Task<string> ExtractTextFromFileAsync(IFormFile file)
    {
        using var content = new MultipartFormDataContent();
        var stream = new StreamContent(file.OpenReadStream());
        stream.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(
            file.ContentType ?? "application/octet-stream");

        content.Add(stream, "file", file.FileName);

        var response = await _extractorClient.PostAsync("/v1/extract", content);

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync();
            throw new Exception($"Extraction échouée: {error}");
        }

        // Python retourne { text: "...", metadata: {...} }
        var result = await response.Content.ReadFromJsonAsync<ExtractResponse>();
        return result?.Text ?? string.Empty;
    }

    // Ajouter cette classe dans le même fichier
    private class ExtractResponse
    {
        public string Text { get; set; } = string.Empty;
        public object? Metadata { get; set; }
    }

    private async Task<List<Chunk>> SplitTextAsync(string text, Guid documentId)
    {
        var request = new
        {
            text = text,
            filename = documentId.ToString(),
            chunk_size = 500,
            chunk_overlap = 50
        };

        var response = await _splitterClient.PostAsJsonAsync("/v1/split", request);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<SplitResponseDto>();

        return result?.Chunks.Select(c => new Chunk
        {
            Text = c.PageContent,
            PageContent = c.PageContent,
            Index = c.Metadata.ChunkIndex,
            FileName = c.Metadata.FileName ?? c.Metadata.Source,  // ← fallback Source
            Metadata = c.Metadata
        }).ToList() ?? new List<Chunk>();
    }

    private async Task<List<QdrantPoint>> GenerateQdrantPointsAsync(
    List<Chunk> chunks, Guid documentId, string originalFileName)
    {
        var texts = chunks.Select(c => c.Text).ToList();
        var vectors = await GetEmbeddingsBatchAsync(texts, CancellationToken.None);

        return chunks.Zip(vectors, (chunk, vector) => new QdrantPoint
        {
            Id = Guid.NewGuid(),
            Vector = vector,
            Payload = new Dictionary<string, object>
            {
                ["document_id"] = documentId.ToString(),
                ["chunk_index"] = chunk.Index,
                ["text"] = chunk.Text,

                // ✅ Toujours le vrai nom de fichier original
                ["file_name"] = originalFileName,

                // ✅ page_number depuis metadata si disponible
                ["page_number"] = chunk.Metadata?.PageNumber ?? chunk.Index,

                ["ingestion_date"] = DateTime.UtcNow.ToString("o")
            }
        }).ToList();
    }



    private async Task<List<float[]>> GetEmbeddingsBatchAsync(
    List<string> texts, CancellationToken ct)
    {
        const int batchSize = 50;
        var allEmbeddings = new List<float[]>();

        for (int i = 0; i < texts.Count; i += batchSize)
        {
            var batch = texts.Skip(i).Take(batchSize).ToList();
            var response = await _embeddingClient.PostAsJsonAsync(
                "/v1/embeddings", new { input = batch }, ct);
            response.EnsureSuccessStatusCode();

            var result = await response.Content.ReadFromJsonAsync<EmbeddingServiceResponse>(
                cancellationToken: ct)
                ?? throw new InvalidOperationException("Réponse embedding vide");

            allEmbeddings.AddRange(result.Embeddings);
        }

        return allEmbeddings;
    }




    private class EmbeddingServiceResponse
    {
        [JsonPropertyName("embeddings")]
        public List<float[]> Embeddings { get; set; } = new();

        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;
    }

    

    private class EmbeddingResponse
    {
        public List<EmbeddingData> Data { get; set; } = new();
    }
    private class EmbeddingData
    {
        [JsonPropertyName("embedding")]
        public float[] Embedding { get; set; } = Array.Empty<float>();
    }

    public async Task<List<DocumentMetadata>> GetAllFilesAsync(string? status = null)
    {
        var query = _dbContext.Documents.Where(d => d.SourceType == "file");

        if (!string.IsNullOrEmpty(status))
            query = query.Where(d => d.Status == status);

        return await query
            .OrderByDescending(d => d.UploadDate)
            .ToListAsync();
    }
    



    public async Task<bool> RetryDocumentAsync(Guid documentId)
    {
        // TODO: Implémenter retry logic
        return false;
    }
    public async Task<bool> DeleteDocumentAsync(Guid id)
    {
        // 1. Recherche du document en base PostgreSQL
        var document = await _dbContext.Documents.FindAsync(id);
        if (document == null) return false;

        // 2. Suppression des chunks associés dans Qdrant
        // On le fait avant ou après selon ta politique de tolérance aux pannes
        bool qdrantSuccess = await _qdrantService.DeletePointsByDocumentIdAsync(id);
        if (!qdrantSuccess)
        {
            Console.WriteLine($"⚠️ Attention : Les chunks de Qdrant pour le document {id} n'ont pas pu être totalement nettoyés.");
            // Optionnel : tu peux bloquer la suppression si Qdrant échoue en renvoyant false
        }

        // 3. Suppression du document de PostgreSQL
        _dbContext.Documents.Remove(document);
        await _dbContext.SaveChangesAsync();

        return true;
    }


    // Implémentation
    public async Task<DocumentMetadata?> GetDocumentByIdAsync(Guid id)
    {
        return await _dbContext.Documents.FindAsync(id);
    }
}