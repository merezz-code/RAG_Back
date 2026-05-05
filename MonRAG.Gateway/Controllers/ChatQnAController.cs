using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Net.Http.Json;
using System.Security.Principal;

namespace MonRAG.Gateway.Controllers;

[ApiController]
public class ChatQnAController : ControllerBase
{
    private readonly IWebHostEnvironment _env;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ChatQnAController> _logger;
    

    public ChatQnAController(
        IHttpClientFactory httpClientFactory,
        ILogger<ChatQnAController> logger,
        IWebHostEnvironment env)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _env = env;
    }
    [HttpGet("/site_integration/template_list")]
    public IActionResult FakeTemplateList()
    {
        return Ok(new { templates = new object[] { } });
    }

    // ─── Status du pipeline ──────────────────────────
    [AllowAnonymous]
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
                        new { name = "Embedding",    internalService = new { serviceName = "v1:embedding-svc",      config = new Dictionary<string, string> { { "model_server", "tei" } } } },
                        new { name = "TeiEmbedding", internalService = new { serviceName = "v1:tei-embedding-svc",  config = new Dictionary<string, string> { { "connector", "langchain" } } } },
                        new { name = "Retriever",    internalService = new { serviceName = "v1:retriever-svc",      config = new Dictionary<string, string> { { "vector_db", "redis" } } } },
                        new { name = "VectorDb",     internalService = new { serviceName = "v1:redis-vector-db",    config = new Dictionary<string, string>() } },
                        new { name = "Reranking",    internalService = new { serviceName = "v1:reranking-svc",      config = new Dictionary<string, string> { { "model_server", "tei" } } } },
                        new { name = "TeiReranking", internalService = new { serviceName = "v1:tei-reranking-svc",  config = new Dictionary<string, string>() } },
                        new { name = "Llm",          internalService = new { serviceName = "v1:llm-svc",            config = new Dictionary<string, string> { { "model_server", "vllm" } } } },
                        new { name = "VllmService",  internalService = new { serviceName = "v1:vllm-service-m",     config = new Dictionary<string, string>() } }
                    }
                    }
                },
                routerConfig = new { name = "router", serviceName = "router-service" }
            },
            status = new
            {
                accessUrl = "http://localhost:5000",
                annotations = new Dictionary<string, string>(),
                condition = new { },
                status = "ready"
            }
        });
    }
    // ─── Chat principal avec streaming ───────────────
    [HttpPost("/api/v1/chatqna")]
    public async Task Chat([FromBody] ChatRequest request)
    {
        Response.Headers.Append("Content-Type", "text/event-stream");
        Response.Headers.Append("Cache-Control", "no-cache");
        Response.Headers.Append("Connection", "keep-alive");

        var client = _httpClientFactory.CreateClient("orchestrator");

        var orchestratorResponse = await client.PostAsJsonAsync(
            "/api/pipeline/chat", request
        );

        var stream = await orchestratorResponse.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        while (!reader.EndOfStream)
        {
            var line = await reader.ReadLineAsync();
            if (line != null)
            {
                await Response.WriteAsync(line + "\n");
                await Response.Body.FlushAsync();
            }
        }
    }

    // ─── System fingerprint (paramètres services) ────
    [HttpPost("/v1/system_fingerprint/append_arguments")]
    public IActionResult GetParameters([FromBody] object body)
    {
        return Ok(new
        {
            parameters = new[]
            {
                new
                {
                    service = "llm",
                    args = new[]
                    {
                        new { name = "temperature", value = "0.7", type = "float" },
                        new { name = "max_tokens",  value = "1024", type = "int" }
                    }
                },
                new
                {
                    service = "retriever",
                    args = new[]
                    {
                        new { name = "top_k", value = "10", type = "int" }
                    }
                },
                new
                {
                    service = "reranker",
                    args = new[]
                    {
                        new { name = "top_n", value = "3", type = "int" }
                    }
                }
            }
        });
    }

    // ─── Changer arguments ───────────────────────────
    [HttpPost("/v1/system_fingerprint/change_arguments")]
    public IActionResult ChangeArguments([FromBody] object body)
    {
        return Ok(new { status = "success" });
    }

    // ─── Retriever query ─────────────────────────────
    [HttpPost("/api/v1/edp/retrieve")]
    public async Task<IActionResult> Retrieve([FromBody] RetrieverRequest request)
    {
        var client = _httpClientFactory.CreateClient("orchestrator");
        var response = await client.PostAsJsonAsync("/api/pipeline/retrieve", request);
        var result = await response.Content.ReadFromJsonAsync<object>();
        return Ok(result);
    }

    // ─── Presigned URL pour upload ───────────────────
    [HttpPost("/api/v1/edp/presignedUrl")]
    public IActionResult GetPresignedUrl([FromBody] PresignedUrlRequest request)
    {
        var uploadUrl = $"http://localhost:5001/api/ingestion/upload?filename={request.ObjectName}";
        return Ok(new { url = uploadUrl });
    }
}

// ─── DTOs ────────────────────────────────────────────
public record ChatRequest(
    List<ChatMessage> Messages,
    bool Stream = true
);

public record ChatMessage(string Role, string Content);

public record RetrieverRequest(string Text, int TopK = 10);

public record PresignedUrlRequest(
    string ObjectName,
    string Method,
    string BucketName
);