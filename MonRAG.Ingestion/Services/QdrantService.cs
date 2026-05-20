using Microsoft.Extensions.Options;
using MonRAG.Shared.Models;
using System.Net.Http.Json;

namespace MonRAG.Ingestion.Services;

public interface IQdrantService
{
    Task<bool> CreateCollectionIfNotExistsAsync(CancellationToken ct = default);
    Task UpsertPointsAsync(IEnumerable<QdrantPoint> points, CancellationToken ct = default);
    Task<bool> DeletePointsByDocumentIdAsync(Guid documentId, CancellationToken ct = default);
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
        _vectorSize = cfg.VectorSize;   // ← lu depuis appsettings (768)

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
                var body = new
                {
                    vectors = new { size = _vectorSize, distance = "Cosine" }
                };
                var createResp = await _http.PutAsJsonAsync(
                    $"collections/{_collectionName}", body, ct);
                createResp.EnsureSuccessStatusCode();
                Console.WriteLine($"✅ Collection créée : {_collectionName} (dim={_vectorSize})");
            }
            else
            {
                Console.WriteLine($"✅ Collection '{_collectionName}' existe déjà.");
            }

            // ✅ Créer l'index payload sur document_id (idempotent)
            await CreatePayloadIndexAsync("document_id", "keyword", ct);
            await CreatePayloadIndexAsync("file_name", "keyword", ct);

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
        var body = new
        {
            field_name = fieldName,
            field_schema = fieldType   // "keyword" pour les strings, "integer" pour les ints
        };

        var resp = await _http.PutAsJsonAsync(
            $"collections/{_collectionName}/index", body, ct);

        if (resp.IsSuccessStatusCode)
            Console.WriteLine($"✅ Index payload créé : {fieldName}");
        else
        {
            var err = await resp.Content.ReadAsStringAsync(ct);
            Console.WriteLine($"⚠️ Index {fieldName} : {err}");
            // Ne pas throw — l'index peut déjà exister
        }
    }

    public async Task UpsertPointsAsync(
        IEnumerable<QdrantPoint> points, CancellationToken ct = default)
    {
        var list = points.ToList();
        if (list.Count == 0) return;

        // Vérifie la dimension avant d'envoyer
        var firstDim = list[0].Vector?.Length ?? 0;
        if (firstDim != _vectorSize)
            throw new InvalidOperationException(
                $"Dimension mismatch: vecteur={firstDim} mais collection attend {_vectorSize}. " +
                $"Vérifiez que le modèle d'embedding et VectorSize dans appsettings sont cohérents.");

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
    public async Task<bool> DeletePointsByDocumentIdAsync(Guid documentId, CancellationToken ct = default)
    {
        try
        {
            // Payload filter : supprime tous les points où "document_id" correspond
            var body = new
            {
                filter = new
                {
                    must = new[]
                    {
                    new
                    {
                        key = "document_id", // Assure-toi que c'est bien la clé stockée dans ton payload lors de l'upsert
                        match = new { value = documentId.ToString() }
                    }
                }
                }
            };

            var response = await _http.PostAsJsonAsync(
                $"collections/{_collectionName}/points/delete", body, ct);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(ct);
                Console.WriteLine($"❌ Échec de la suppression Qdrant : {error}");
                return false;
            }

            Console.WriteLine($"🗑️ Chunks liés au document {documentId} supprimés avec succès de Qdrant.");
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ Erreur lors de la suppression dans Qdrant : {ex.Message}");
            return false;
        }
    }
}