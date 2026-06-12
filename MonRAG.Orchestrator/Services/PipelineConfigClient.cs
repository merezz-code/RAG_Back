// MonRAG.Orchestrator/Services/PipelineConfigClient.cs
//
// Récupère la configuration depuis MonRAG.Admin et la mappe sur PipelineSettings.
// Cache 30 s (configurable) pour ne pas surcharger l'Admin.

using Microsoft.Extensions.Caching.Memory;
using MonRAG.Shared.Models;
using System.Text.Json;

namespace MonRAG.Orchestrator.Services;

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

    public void Invalidate() => _cache.Remove(CacheKey);

    // ── Fetch ─────────────────────────────────────────────────────────────────

    private async Task<PipelineSettings> FetchFromAdminAsync(CancellationToken ct)
    {
        try
        {
            var response = await _http.GetAsync("/api/admin/pipeline/config", ct);
            response.EnsureSuccessStatusCode();

            var raw = await response.Content.ReadAsStringAsync(ct);
            var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(raw, JsonOpts)
                       ?? new();

            var settings = MapToConfig(dict);
            _logger.LogInformation(
                "✅ Config Admin chargée — guardrailIn={GI} guardrailOut={GO} topK={K} topN={N}",
                settings.InputGuardrailEnabled, settings.OutputGuardrailEnabled,
                settings.RetrieverK, settings.TopN);
            return settings;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "⚠️ Admin inaccessible → valeurs par défaut");
            return new PipelineSettings();
        }
    }

    // ── Mapping dict plat → PipelineSettings ─────────────────────────────────

    private static PipelineSettings MapToConfig(Dictionary<string, JsonElement> d)
    {
        T Get<T>(string key, T fallback)
        {
            if (!d.TryGetValue(key, out var el)) return fallback;
            try { return el.Deserialize<T>() ?? fallback; }
            catch { return fallback; }
        }

        // ── Guardrails : active si au moins 1 scanner est enabled ─────────────
        bool InputGuardrailEnabled = IsAnyGuardrailScannerEnabled(d, "input_guardrail_params");
        bool OutputGuardrailEnabled = IsAnyGuardrailScannerEnabled(d, "output_guardrail_params");
        var inputGuardrailParams = Get("input_guardrail_params", new Dictionary<string, JsonElement>());

        var outputGuardrailParams = Get("output_guardrail_params", new Dictionary<string, JsonElement>());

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

            // Guardrails (flag calculé)

            InputGuardrailParams = inputGuardrailParams,
            OutputGuardrailParams = outputGuardrailParams,

            // Prompts (depuis Admin → template stocké en DB via PipelineConfigService)
            SystemPromptTemplate = Get("system_prompt_template",
                "Tu es un assistant IA expert spécialisé dans les documents financiers et réglementaires.\n" +
                "Utilise uniquement les documents suivants pour répondre :\n{reranked_docs}\n\n" +
                "Historique de la conversation :\n{conversation_history}"),

            UserPromptTemplate = Get("user_prompt_template", "{user_prompt}"),

            // Low-confidence
            LowConfidenceThreshold = Get("low_confidence_threshold", 0.0),
        };
    }

    /// <summary>
    /// Parcourt guardrail_params et retourne true si au moins un scanner
    /// a "enabled": true.  Utilisé pour activer/désactiver le passage
    /// par le microservice Guardrails.
    /// </summary>
    private static bool IsAnyGuardrailScannerEnabled(
        Dictionary<string, JsonElement> d, string paramKey)
    {
        if (!d.TryGetValue(paramKey, out var el)) return false;

        try
        {
            foreach (var scanner in el.EnumerateObject())
            {
                if (scanner.Value.ValueKind == JsonValueKind.Object &&
                    scanner.Value.TryGetProperty("enabled", out var enabledEl) &&
                    enabledEl.GetBoolean())
                    return true;
            }
        }
        catch { /* malformed JSON — on ignore */ }

        return false;
    }
}