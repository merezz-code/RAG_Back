using Microsoft.Extensions.Options;
using MonRAG.Ingestion.Models;
using MonRAG.Shared.Models;
using System.Net.Http.Json;

namespace MonRAG.Ingestion.Services;

public interface IQdrantService
{
    Task<bool> CreateCollectionIfNotExistsAsync(CancellationToken ct = default);
    Task UpsertPointsAsync(IEnumerable<QdrantPoint> points, CancellationToken ct = default);
    Task<bool> DeletePointsByDocumentIdAsync(Guid documentId, CancellationToken ct = default);

    // ← NOUVEAU : suppression par source_url (pour delta URL ingestion)
    Task<bool> DeletePointsBySourceUrlAsync(string sourceUrl, CancellationToken ct = default);
}

public class QdrantService : IQdrantService
{
    private readonly HttpClient _http;
    private readonly string _collectionName;
    private readonly int _vectorSize;

    public QdrantService(IOptions<QdrantConfig> config, IHttpClientFactory factory)
    {
        var cfg = config.Value;
        _collectionName = cfg.CollectionName;
        _vectorSize = cfg.VectorSize;

        _http = factory.CreateClient("Qdrant");
        _http.BaseAddress = new Uri(cfg.Url.TrimEnd('/') + "/");
        _http.DefaultRequestHeaders.Add("api-key", cfg.ApiKey);
        _http.Timeout = TimeSpan.FromSeconds(120);

        Console.WriteLine($"🔌 Qdrant → {cfg.Url}  collection={_collectionName}  dim={_vectorSize}");
    }

    public async Task<bool> CreateCollectionIfNotExistsAsync(CancellationToken ct = default)
    {
        try
        {
            var check = await _http.GetAsync($"collections/{_collectionName}", ct);

            if (!check.IsSuccessStatusCode)
            {
                var body = new { vectors = new { size = _vectorSize, distance = "Cosine" } };
                var createResp = await _http.PutAsJsonAsync(
                    $"collections/{_collectionName}", body, ct);
                createResp.EnsureSuccessStatusCode();
                Console.WriteLine($"✅ Collection créée : {_collectionName} (dim={_vectorSize})");
            }
            else
            {
                Console.WriteLine($"✅ Collection '{_collectionName}' existe déjà.");
            }

            // Indexes payload (idempotents)
            await CreatePayloadIndexAsync("document_id", "keyword", ct);
            await CreatePayloadIndexAsync("file_name", "keyword", ct);
            await CreatePayloadIndexAsync("source_url", "keyword", ct);   // ← NOUVEAU

            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ Erreur Qdrant: {ex.Message}");
            return false;
        }
    }

    private async Task CreatePayloadIndexAsync(
        string fieldName, string fieldType, CancellationToken ct)
    {
        var body = new { field_name = fieldName, field_schema = fieldType };
        var resp = await _http.PutAsJsonAsync(
            $"collections/{_collectionName}/index", body, ct);

        if (resp.IsSuccessStatusCode)
            Console.WriteLine($"✅ Index payload créé : {fieldName}");
        else
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            Console.WriteLine($"⚠️ Index {fieldName} : {err}");
        }
    }

    public async Task UpsertPointsAsync(
        IEnumerable<QdrantPoint> points, CancellationToken ct = default)
    {
        var list = points.ToList();
        if (list.Count == 0) return;

        var firstDim = list[0].Vector?.Length ?? 0;
        if (firstDim != _vectorSize)
            throw new InvalidOperationException(
                $"Dimension mismatch: vecteur={firstDim} mais collection attend {_vectorSize}.");

        var body = new
        {
            points = list.Select(p => new
            {
                id = p.Id.ToString(),
                vector = p.Vector,
                payload = p.Payload
            }).ToList()
        };

        var response = await _http.PutAsJsonAsync(
            $"collections/{_collectionName}/points?wait=true", body, ct);

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(ct);
            throw new Exception($"Qdrant upsert échoué: {error}");
        }

        Console.WriteLine($"✅ {list.Count} points indexés dans '{_collectionName}'");
    }

    public async Task<bool> DeletePointsByDocumentIdAsync(
        Guid documentId, CancellationToken ct = default)
        => await DeleteByPayloadMatchAsync("document_id", documentId.ToString(), ct);

    // ← NOUVEAU
    public async Task<bool> DeletePointsBySourceUrlAsync(
        string sourceUrl, CancellationToken ct = default)
        => await DeleteByPayloadMatchAsync("source_url", sourceUrl, ct);

    // ── Méthode générique privée ──────────────────────────────────────────────
    private async Task<bool> DeleteByPayloadMatchAsync(
        string key, string value, CancellationToken ct)
    {
        try
        {
            var body = new
            {
                filter = new
                {
                    must = new[]
                    {
                        new { key = key, match = new { value = value } }
                    }
                }
            };

            var response = await _http.PostAsJsonAsync(
                $"collections/{_collectionName}/points/delete", body, ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                Console.WriteLine($"❌ Échec suppression Qdrant [{key}={value}] : {error}");
                return false;
            }

            Console.WriteLine($"🗑️ Points Qdrant supprimés [{key}={value}]");
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ Erreur Qdrant delete : {ex.Message}");
            return false;
        }
    }
}