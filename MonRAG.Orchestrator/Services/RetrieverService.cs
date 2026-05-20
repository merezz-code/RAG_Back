using Microsoft.Extensions.Options;
using MonRAG.Shared.Models;
using Qdrant.Client;
using Qdrant.Client.Grpc;

namespace MonRAG.Orchestrator.Services;

public interface IRetrieverService
{
    Task<List<RetrievedChunk>> SearchAsync(
        float[] queryVector,
        int limit = 10,
        float scoreThreshold = 0.7f,
        CancellationToken ct = default);
}

public class RetrieverService : IRetrieverService
{
    private readonly QdrantClient _client;
    private readonly string _collectionName;

    public RetrieverService(IOptions<QdrantConfig> config)
    {
        var cfg = config.Value;
        _collectionName = cfg.CollectionName;

        _client = new QdrantClient(cfg.Url, apiKey: cfg.ApiKey);
    }

    public async Task<List<RetrievedChunk>> SearchAsync(
        float[] queryVector,
        int limit = 10,
        float scoreThreshold = 0.7f,
        CancellationToken ct = default)
    {
        var results = await _client.SearchAsync(
            collectionName: _collectionName,
            vector: queryVector,                    
            limit: (ulong)limit,
            scoreThreshold: scoreThreshold,
            cancellationToken: ct);

        return results.Select(hit => new RetrievedChunk
        {
            Id = Guid.Parse(hit.Id.Uuid),          // Important : .Uuid
            Score = (float)hit.Score,
            Payload = hit.Payload.ToDictionary(
                kvp => kvp.Key,
                kvp => GetPayloadValue(kvp.Value))
        }).ToList();
    }

    private object? GetPayloadValue(Value? value)
    {
        if (value == null) return null;
        if (!string.IsNullOrEmpty(value.StringValue)) return value.StringValue;
        if (value.IntegerValue != 0) return value.IntegerValue;
        if (value.DoubleValue != 0) return value.DoubleValue;
        if (value.BoolValue) return value.BoolValue;
        return value.ToString();
    }
}

// Modèle de retour
public class RetrievedChunk
{
    public Guid Id { get; set; }
    public float Score { get; set; }
    public Dictionary<string, object> Payload { get; set; } = new();
}