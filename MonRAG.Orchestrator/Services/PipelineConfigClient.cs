using Microsoft.Extensions.Caching.Memory;
using MonRAG.Shared.Models;
using System.Text.Json;

namespace MonRAG.Orchestrator.Services;

/// <summary>
/// Récupère la configuration pipeline depuis MonRAG.Admin (:5004)
/// et la met en cache pendant 30 secondes pour ne pas surcharger l'Admin.
/// </summary>
public class PipelineConfigClient
{
    private readonly HttpClient _http;
    private readonly IMemoryCache _cache;
    private readonly ILogger<PipelineConfigClient> _logger;

    private const string CacheKey = "pipeline_config";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public PipelineConfigClient(
        HttpClient http,
        IMemoryCache cache,
        ILogger<PipelineConfigClient> logger)
    {
        _http = http;
        _cache = cache;
        _logger = logger;
    }

    // ── API publique ──────────────────────────────────────────────────────────

    public async Task<PipelineSettings> GetAsync(CancellationToken ct = default)
    {
        if (_cache.TryGetValue(CacheKey, out PipelineSettings? cached) && cached is not null)
            return cached;

        var fresh = await FetchFromAdminAsync(ct);
        _cache.Set(CacheKey, fresh, CacheTtl);
        return fresh;
    }

    /// <summary>Force le rechargement au prochain appel (utile après un SaveConfig).</summary>
    public void Invalidate() => _cache.Remove(CacheKey);

    // ── Fetch ─────────────────────────────────────────────────────────────────

    private async Task<PipelineSettings> FetchFromAdminAsync(CancellationToken ct)
    {
        try
        {
            var response = await _http.GetAsync("/api/admin/pipeline/config", ct);
            response.EnsureSuccessStatusCode();

            var raw = await response.Content.ReadAsStringAsync(ct);

            // L'Admin retourne un Dictionary<string, object> plat
            var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(raw, JsonOpts)
                       ?? new();

            return MapToConfig(dict);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "⚠️ Impossible de lire la config Admin → valeurs par défaut.");
            return new PipelineSettings();  // fallback: valeurs par défaut du record
        }
    }

    // ── Mapping dict plat → PipelineSettings ───────────────────────────────────

    private static PipelineSettings MapToConfig(Dictionary<string, JsonElement> d)
    {
        T Get<T>(string key, T fallback)
        {
            if (!d.TryGetValue(key, out var el)) return fallback;
            try { return el.Deserialize<T>() ?? fallback; }
            catch { return fallback; }
        }

        return new PipelineSettings
        {
            // LLM
            MaxNewTokens = Get("max_new_tokens", 1024),
            TopK = Get("top_k", 50),
            TopP = Get("top_p", 0.95),
            Temperature = Get("temperature", 0.7),
            RepetitionPenalty = Get("repetition_penalty", 1.05),
            Stream = Get("stream", true),

            // Retriever
            RetrieverK = Get("k", 10),
            SearchType = Get("search_type", "similarity"),
            DistanceThreshold = Get<double?>("distance_threshold", null),
            FetchK = Get("fetch_k", 20),
            LambdaMult = Get("lambda_mult", 0.5),
            ScoreThreshold = Get("score_threshold", 0.5),

            // Reranker
            TopN = Get("top_n", 3),
            RerankScoreThreshold = Get<double?>("rerank_score_threshold", null),

            // Prompts
            SystemPromptTemplate = Get("system_prompt_template",
                "Tu es un assistant IA expert spécialisé dans les documents financiers et réglementaires.\n" +
        "Utilise uniquement les documents suivants pour répondre :\n{reranked_docs}\n\n" +
        "Historique de la conversation :\n{conversation_history}"),

            UserPromptTemplate = Get("user_prompt_template",
                "{user_prompt}")
        };
    }
}