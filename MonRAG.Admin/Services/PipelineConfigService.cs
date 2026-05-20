using Microsoft.EntityFrameworkCore;
using MonRAG.Admin.Data;
using MonRAG.Shared.Models;
using System.Text.Json;

namespace MonRAG.Admin.Services;

public interface IPipelineConfigService
{
    Task<Dictionary<string, JsonElement>> GetAllAsync();
    Task SaveManyAsync(Dictionary<string, JsonElement> parameters);
    Task<JsonElement?> GetByKeyAsync(string key);
    Task SaveOneAsync(string key, JsonElement value);
    Task ResetToDefaultsAsync();
}

public class PipelineConfigService : IPipelineConfigService
{
    private readonly AdminDbContext _db;
    private readonly ILogger<PipelineConfigService> _logger;

    public PipelineConfigService(AdminDbContext db, ILogger<PipelineConfigService> logger)
    {
        _db = db;
        _logger = logger;
    }

    // ─── Lire toute la config ─────────────────────────
    public async Task<Dictionary<string, JsonElement>> GetAllAsync()
    {
        // Charger les defaults
        var result = GetDefaultParameters();

        // Écraser avec les valeurs sauvegardées en base
        var saved = await _db.PipelineConfigs.ToListAsync();
        foreach (var config in saved)
        {
            try
            {
                var element = JsonSerializer.Deserialize<JsonElement>(config.Value);
                result[config.Key] = element;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Erreur parsing config {Key}: {Error}", config.Key, ex.Message);
            }
        }

        return result;
    }

    // ─── Sauvegarder plusieurs paramètres ────────────
    public async Task SaveManyAsync(Dictionary<string, JsonElement> parameters)
    {
        foreach (var (key, value) in parameters)
        {
            await SaveOneAsync(key, value);
        }
    }

    // ─── Sauvegarder un paramètre ────────────────────
    public async Task SaveOneAsync(string key, JsonElement value)
    {
        var json = JsonSerializer.Serialize(value);
        var existing = await _db.PipelineConfigs
            .FirstOrDefaultAsync(c => c.Key == key);

        if (existing != null)
        {
            existing.Value = json;
            existing.UpdatedAt = DateTime.UtcNow;
            _logger.LogInformation("Mise à jour config: {Key}", key);
        }
        else
        {
            _db.PipelineConfigs.Add(new PipelineConfig
            {
                Key = key,
                Value = json
            });
            _logger.LogInformation("Création config: {Key}", key);
        }

        await _db.SaveChangesAsync();
    }

    // ─── Lire une clé ────────────────────────────────
    public async Task<JsonElement?> GetByKeyAsync(string key)
    {
        var config = await _db.PipelineConfigs
            .FirstOrDefaultAsync(c => c.Key == key);

        if (config == null) return null;

        return JsonSerializer.Deserialize<JsonElement>(config.Value);
    }

    // ─── Reset aux valeurs par défaut ────────────────
    public async Task ResetToDefaultsAsync()
    {
        _db.PipelineConfigs.RemoveRange(_db.PipelineConfigs);
        await _db.SaveChangesAsync();
        _logger.LogInformation("Config réinitialisée aux defaults");
    }

    // ─── Valeurs par défaut ──────────────────────────
    private Dictionary<string, JsonElement> GetDefaultParameters()
    {
        var defaultJson = JsonSerializer.Serialize(new
        {
            // LLM
            max_new_tokens = 1024,
            top_k = 50,
            top_p = 0.95,
            typical_p = 1.0,
            temperature = 0.7,
            repetition_penalty = 1.05,
            stream = true,

            // Retriever
            search_type = "similarity",
            k = 10,
            distance_threshold = (double?)null,
            fetch_k = 20,
            lambda_mult = 0.5,
            score_threshold = 0.5,

            // Reranker
            top_n = 3,
            rerank_score_threshold = (double?)null,

            // Prompt Template
            user_prompt_template = "User: {query}",
            system_prompt_template = "You are a helpful assistant.",

            // Input Guard
            input_guardrail_params = new
            {
                prompt_injection_scanner = new { enabled = false },
                ban_substrings_scanner = new
                {
                    enabled = false,
                    substrings = Array.Empty<string>()
                },
                code_scanner = new { enabled = false },
                invisible_text_scanner = new { enabled = false },
                regex_scanner = new
                {
                    enabled = false,
                    patterns = Array.Empty<string>()
                },
                secrets_scanner = new { enabled = false },
                sentiment_scanner = new { enabled = false, threshold = 0.0 },
                token_limit_scanner = new { enabled = false, max_tokens = 1000 },
                toxicity_scanner = new
                {
                    enabled = false,
                    threshold = 0.5,
                    match_type = "full_match"
                }
            },

            // Output Guard
            output_guardrail_params = new
            {
                prompt_injection_scanner = new { enabled = false },
                ban_substrings_scanner = new
                {
                    enabled = false,
                    substrings = Array.Empty<string>()
                },
                code_scanner = new { enabled = false },
                invisible_text_scanner = new { enabled = false },
                regex_scanner = new
                {
                    enabled = false,
                    patterns = Array.Empty<string>()
                },
                secrets_scanner = new { enabled = false },
                sentiment_scanner = new { enabled = false, threshold = 0.0 },
                token_limit_scanner = new { enabled = false, max_tokens = 1000 },
                toxicity_scanner = new
                {
                    enabled = false,
                    threshold = 0.5,
                    match_type = "full_match"
                }
            }
        });

        // Convertir en Dictionary<string, JsonElement>
        var root = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(defaultJson)!;
        return root;
    }
}