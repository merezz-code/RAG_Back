using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MonRAG.Ingestion.Data;
using MonRAG.Ingestion.Models;
using MonRAG.Shared.HttpClients;
using MonRAG.Shared.Models;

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
    private readonly IntelAIClient _intel;
    private readonly string _collectionName;

    public IngestionService(
        IngestionDbContext dbContext,
        IQdrantService qdrantService,
        IntelAIClient intel,
        IOptions<QdrantConfig> qdrantConfig)
    {
        _dbContext = dbContext;
        _qdrantService = qdrantService;
        _intel = intel;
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
            UserId = userId,
            SourceType = "file"
        };

        _dbContext.Documents.Add(document);
        await _dbContext.SaveChangesAsync();

        try
        {
            // ── Step 1 : Extraction ───────────────────────────────────────
            await using var stream = file.OpenReadStream();
            var extracted = await _intel.ExtractTextAsync(stream, file.FileName);

            if (string.IsNullOrWhiteSpace(extracted.Text))
                throw new Exception("Aucun texte extrait du document.");

            // ── Step 2 : LateChunk (embed inclus) ────────────────────────
            List<LateChunkResult> chunks;
            try
            {
                chunks = await _intel.LateChunkAsync(
                    text: extracted.Text,
                    filename: file.FileName);
            }
            catch
            {
                // Fallback : split + embed classique
                var splits = await _intel.SplitTextAsync(
                    text: extracted.Text,
                    filename: file.FileName);

                var vectors = await _intel.EmbedBatchAsync(
                    splits.Select(s => s.Content).ToList());

                chunks = splits.Zip(vectors, (s, v) =>
                    new LateChunkResult(s.Content, s.Source, s.ChunkIndex, v)
                ).ToList();
            }

            if (chunks.Count == 0)
                throw new Exception("Aucun chunk généré.");

            document.ChunksCount = chunks.Count;
            document.CollectionName = _collectionName;

            // ── Step 3 : Indexation Qdrant ────────────────────────────────
            var points = chunks.Select(c => new QdrantPoint
            {
                Id = Guid.NewGuid(),
                Vector = c.Embedding.ToArray(),
                Payload = new Dictionary<string, object>
                {
                    ["document_id"] = document.Id.ToString(),
                    ["chunk_index"] = c.ChunkIndex,
                    ["text"] = c.Text,
                    ["file_name"] = document.OriginalFileName,
                    ["page_number"] = c.ChunkIndex,
                    ["ingestion_date"] = DateTime.UtcNow.ToString("o")
                }
            }).ToList();

            await _qdrantService.UpsertPointsAsync(points);
            document.Status = "ingested";
        }
        catch (Exception ex)
        {
            document.Status = "error";
            document.ErrorMessage = ex.Message[..Math.Min(500, ex.Message.Length)];
            Console.WriteLine($"❌ ERREUR PIPELINE: {ex}");
        }
        finally
        {
            document.LastUpdated = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync();
        }

        return true;
    }

    public async Task<List<DocumentMetadata>> GetAllFilesAsync(string? status = null)
    {
        var query = _dbContext.Documents.Where(d => d.SourceType == "file");
        if (!string.IsNullOrEmpty(status))
            query = query.Where(d => d.Status == status);
        return await query.OrderByDescending(d => d.UploadDate).ToListAsync();
    }

    public async Task<bool> DeleteDocumentAsync(Guid id)
    {
        var document = await _dbContext.Documents.FindAsync(id);
        if (document == null) return false;

        bool qdrantOk = await _qdrantService.DeletePointsByDocumentIdAsync(id);
        if (!qdrantOk)
            Console.WriteLine($"⚠️ Qdrant cleanup partiel pour document {id}");

        _dbContext.Documents.Remove(document);
        await _dbContext.SaveChangesAsync();
        return true;
    }

    public Task<bool> RetryDocumentAsync(Guid documentId) =>
        Task.FromResult(false);

    public async Task<DocumentMetadata?> GetDocumentByIdAsync(Guid id)
        => await _dbContext.Documents.FindAsync(id);
}