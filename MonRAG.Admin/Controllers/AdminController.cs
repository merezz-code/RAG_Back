using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MonRAG.Admin.Services;
using System.Text.Json;

namespace MonRAG.Admin.Controllers;

[ApiController]
public class AdminController : ControllerBase
{
    private readonly IPipelineConfigService _configService;
    private readonly ILogger<AdminController> _logger;

    public AdminController(IPipelineConfigService configService, ILogger<AdminController> logger)
    {
        _configService = configService;
        _logger = logger;
    }

   
    [HttpGet("/api/v1/chatqa/status")]
    public IActionResult GetStatus()
    {
        return Ok(new
        {
            apiVersion = "gmc.opea.io/v1alpha3",
            kind = "GMConnector",
            metadata = new
            {
                name = "chatqa",
                @namespace = "chatqa",
                annotations = new Dictionary<string, string>(),
                creationTimestamp = "2025-01-01T00:00:00Z",
                generation = 1,
                labels = new Dictionary<string, string>(),
                managedFields = Array.Empty<object>(),
                resourceVersion = "1",
                uid = "00000000-0000-0000-0000-000000000001"
            },
            spec = new
            {
                nodes = new
                {
                    root = new
                    {
                        routerType = "Sequence",
                        steps = new[]
                        {
                            new { name = "Embedding", internalService = new { serviceName = "v1:embedding-svc", config = new Dictionary<string, string> { { "model_server", "tei" } } } },
                            new { name = "TeiEmbedding", internalService = new { serviceName = "v1:tei-embedding-svc", config = new Dictionary<string, string> { { "connector", "langchain" } } } },
                            new { name = "Retriever", internalService = new { serviceName = "v1:retriever-svc", config = new Dictionary<string, string> { { "vector_db", "redis" } } } },
                            new { name = "VectorDb", internalService = new { serviceName = "v1:redis-vector-db", config = new Dictionary<string, string>() } },
                            new { name = "Reranking", internalService = new { serviceName = "v1:reranking-svc", config = new Dictionary<string, string> { { "model_server", "tei" } } } },
                            new { name = "TeiReranking", internalService = new { serviceName = "v1:tei-reranking-svc", config = new Dictionary<string, string>() } },
                            new { name = "PromptTemplate", internalService = new { serviceName = "v1:prompt-template-svc", config = new Dictionary<string, string>() } },
                            new { name = "Input_guard", internalService = new { serviceName = "v1:input-scan-svc", config = new Dictionary<string, string>() } },
                            new { name = "Llm", internalService = new { serviceName = "v1:llm-svc", config = new Dictionary<string, string> { { "model_server", "vllm" } } } },
                            new { name = "VllmService", internalService = new { serviceName = "v1:vllm-service-m", config = new Dictionary<string, string>() } }
                        }
                    }
                },
                routerConfig = new { name = "router", serviceName = "router-service" }
            },
            status = new
            {
                accessUrl = "http://localhost:5000",
                annotations = new Dictionary<string, string>
                {
                    { "Deployment:apps/v1:v1:embedding-svc-deploy", "Ready" },
                    { "Deployment:apps/v1:v1:tei-embedding-svc-deploy", "Ready" },
                    { "Deployment:apps/v1:v1:retriever-svc-deploy", "Ready" },
                    { "Deployment:apps/v1:v1:redis-vector-db-deploy", "Ready" },
                    { "Deployment:apps/v1:v1:reranking-svc-deploy", "Ready" },
                    { "Deployment:apps/v1:v1:tei-reranking-svc-deploy", "Ready" },
                    { "Deployment:apps/v1:v1:prompt-template-svc-deploy", "Ready" },
                    { "Deployment:apps/v1:v1:input-scan-svc-deploy", "Ready" },
                    { "Deployment:apps/v1:v1:llm-svc-deploy", "Ready" },
                    { "Deployment:apps/v1:v1:vllm-service-m-deploy", "Ready" }
                },
                condition = new { },
                status = "ready",
                // Ajout des paramètres des services dans le status
                parameters = new
                {
                    max_new_tokens = 1024,
                    top_k = 50,
                    top_p = 0.95,
                    typical_p = 1.0,
                    temperature = 0.7,
                    repetition_penalty = 1.05,
                    stream = true,
                    search_type = "similarity",
                    k = 10,
                    distance_threshold = (double?)null,
                    fetch_k = 20,
                    lambda_mult = 0.5,
                    score_threshold = 0.5,
                    rerank_score_threshold = (double?)null,
                    top_n = 3,
                    user_prompt_template = "User: {query}",
                    system_prompt_template = "You are a helpful assistant.",
                    // Structure complète pour input_guard
                    input_guardrail_params = new
                    {
                        prompt_injection = new { enabled = true, threshold = (double?)null, match_type = "full" },
                        ban_substrings = new { enabled = false, substrings = (string?)null, match_type = "str", case_sensitive = false, redact = false, contains_all = false },
                        code = new { enabled = false, threshold = (double?)null, languages = (string?)null },
                        invisible_text = new { enabled = false },
                        regex = new { enabled = false, patterns = (string?)null, match_type = "all", redact = false },
                        ban_topics = new { enabled = false, topics = (string?)null, threshold = (double?)null },
                        secrets = new { enabled = false, redact_mode = "all" },
                        sentiment = new { enabled = false, threshold = (double?)null },
                        token_limit = new { enabled = false, limit = (int?)null },
                        toxicity = new { enabled = false, threshold = (double?)null, match_type = "full" }
                    },
                    output_guardrail_params = new
                    {
                        prompt_injection = new { enabled = false, threshold = (double?)null, match_type = "full" },
                        ban_substrings = new { enabled = false, substrings = (string?)null, match_type = "str", case_sensitive = false, redact = false, contains_all = false },
                        code = new { enabled = false, threshold = (double?)null, languages = (string?)null },
                        invisible_text = new { enabled = false },
                        regex = new { enabled = false, patterns = (string?)null, match_type = "all", redact = false },
                        ban_topics = new { enabled = false, topics = (string?)null, threshold = (double?)null },
                        secrets = new { enabled = false, redact_mode = "all" },
                        sentiment = new { enabled = false, threshold = (double?)null },
                        token_limit = new { enabled = false, limit = (int?)null },
                        toxicity = new { enabled = false, threshold = (double?)null, match_type = "full" }
                    },
                }
            }
        });
    }
    
    [HttpGet("api/admin/pipeline/config")]
    public async Task<IActionResult> GetConfig()
    {
        try
        {
            var config = await _configService.GetAllAsync();
            return Ok(config);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erreur GetConfig");
            return StatusCode(500, new { error = ex.Message });
        }
    }

    
    [HttpPost("api/admin/pipeline/config")]
    public async Task<IActionResult> SaveConfig([FromBody] JsonElement body)
    {
        try
        {
            var parameters = body.EnumerateObject()
                .ToDictionary(p => p.Name, p => p.Value.Clone());

            await _configService.SaveManyAsync(parameters);
            return Ok(new { status = "saved", count = parameters.Count });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erreur SaveConfig");
            return StatusCode(500, new { error = ex.Message });
        }
    }

    // ─── Endpoints attendus par le frontend Intel (Graph) ─────────────────

    [AllowAnonymous]
    [HttpPost("/v1/system_fingerprint/append_arguments")]
    public async Task<IActionResult> GetParameters([FromBody] object? body)
    {
        try
        {
            var config = await _configService.GetAllAsync();
            return Ok(new { parameters = config });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Config inaccessible → fallback defaults");
            return Ok(new { parameters = GetDefaultParameters() });
        }
    }

    [AllowAnonymous]
    [HttpPost("/v1/system_fingerprint/change_arguments")]
    public async Task<IActionResult> ChangeArguments([FromBody] List<ChangeArgumentsItem> body)
    {
        try
        {
            var backendPayload = new Dictionary<string, JsonElement>();

            foreach (var item in body)
            {
                switch (item.Name?.ToLower())
                {
                    case "input_guard":
                        var inputMapped = MapGuardArgs(item.Data);
                        foreach (var kv in inputMapped)
                        {
                            backendPayload[kv.Key] = JsonSerializer.SerializeToElement(kv.Value);
                        }
                        break;

                    case "output_guard":
                        var outputMapped = MapGuardArgs(item.Data);
                        foreach (var kv in outputMapped)
                        {
                            backendPayload[kv.Key] = JsonSerializer.SerializeToElement(kv.Value);
                        }
                        break;

                    default:
                        // llm, retriever, reranker, prompt_template, etc.
                        foreach (var prop in item.Data.EnumerateObject())
                        {
                            backendPayload[prop.Name] = prop.Value.Clone();
                        }
                        break;
                }
            }

            await _configService.SaveManyAsync(backendPayload);
            return Ok(new { status = "success" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erreur lors de ChangeArguments");
            return StatusCode(500, new { error = ex.Message });
        }
    }

    // ─── Helpers ───────────────────────────────────────────────────────────

    private static Dictionary<string, object> MapGuardArgs(JsonElement data)
    {
        var keyMap = new Dictionary<string, string>
        {
            ["prompt_injection"] = "prompt_injection_scanner",
            ["ban_substrings"] = "ban_substrings_scanner",
            ["code"] = "code_scanner",
            ["invisible_text"] = "invisible_text_scanner",
            ["regex"] = "regex_scanner",
            ["secrets"] = "secrets_scanner",
            ["sentiment"] = "sentiment_scanner",
            ["token_limit"] = "token_limit_scanner",
            ["toxicity"] = "toxicity_scanner",
            // Ajoute d'autres si nécessaire
        };

        var result = new Dictionary<string, object>();

        foreach (var prop in data.EnumerateObject())
        {
            var backendKey = keyMap.TryGetValue(prop.Name, out var mapped)
                ? mapped
                : prop.Name;

            result[backendKey] = prop.Value;   // On garde la valeur telle quelle (objet)
        }

        return result;
    }

    private static object GetDefaultParameters() => new
    {
        max_new_tokens = 1024,
        top_k = 50,
        top_p = 0.95,
        temperature = 0.7,
        repetition_penalty = 1.05,
        stream = true,
        input_guardrail_params = new
        {
            prompt_injection_scanner = new { enabled = false },
            ban_substrings_scanner = new { enabled = false, substrings = new string[] { } },
            code_scanner = new { enabled = false },
            invisible_text_scanner = new { enabled = false },
            regex_scanner = new { enabled = false, patterns = new string[] { } },
            secrets_scanner = new { enabled = false },
            sentiment_scanner = new { enabled = false, threshold = -0.5 },
            token_limit_scanner = new { enabled = false, limit = 1000 },
            toxicity_scanner = new { enabled = false, threshold = 0.5, match_type = "full_match" }
        },
        output_guardrail_params = new
        {
            prompt_injection_scanner = new { enabled = false },
            toxicity_scanner = new { enabled = false, threshold = 0.5, match_type = "full_match" }
            // Ajoute les autres scanners si besoin
        }
    };
}

// DTO
public record ChangeArgumentsItem(string Name, JsonElement Data);