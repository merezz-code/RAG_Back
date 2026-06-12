// MonRAG.Orchestrator/Program.cs
// Enregistre tous les HttpClients nommés vers les microservices Python
// (Embedding, Retriever, Reranker, Guardrails, LateChunking, TextExtractor, TextSplitter)
// + PipelineConfigClient vers MonRAG.Admin.

using Microsoft.OpenApi;
using MonRAG.Orchestrator.Services;
using MonRAG.Shared.HttpClients;
using MonRAG.Shared.Models;

var builder = WebApplication.CreateBuilder(args);

// ── Swagger ───────────────────────────────────────────────────────────────────
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "MonRAG Orchestrator",
        Version = "v1",
        Description =
            "Orchestrateur RAG : Guardrails → Embed → Retrieve → Rerank → LLM\n" +
            "Ingestion : Extract → Split → LateChunk",
    }));

// ── Config sections ───────────────────────────────────────────────────────────
builder.Services.Configure<AzureOpenAIConfig>(
    builder.Configuration.GetSection("AzureOpenAI"));

// ── Memory cache (PipelineConfigClient TTL 30 s) ──────────────────────────────
builder.Services.AddMemoryCache();

// ── Helpers ───────────────────────────────────────────────────────────────────
var intel = builder.Configuration.GetSection("IntelServices");

Uri Url(string key, string fallback) =>
    new(intel[key] ?? fallback);

// ── PipelineConfigClient → MonRAG.Admin ──────────────────────────────────────
// L'Admin expose GET /api/admin/pipeline/config qui retourne le dict plat.
// La Gateway YARP route /api/admin/* → :5004 (MonRAG.Admin).
builder.Services.AddHttpClient<PipelineConfigClient>(c =>
{
    c.BaseAddress = Url("AdminUrl", "http://localhost:5004");
    c.Timeout = TimeSpan.FromSeconds(5);
});

// ── Named HttpClients — microservices Python ──────────────────────────────────

// :6002 — Embeddings (SentenceTransformers)
builder.Services.AddHttpClient("Embedding", c =>
{
    c.BaseAddress = Url("EmbeddingUrl", "http://localhost:6002");
    c.Timeout = TimeSpan.FromSeconds(60);
});

// :6003 — Retriever (Qdrant search)
builder.Services.AddHttpClient("Retriever", c =>
{
    c.BaseAddress = Url("RetrieverUrl", "http://localhost:6003");
    c.Timeout = TimeSpan.FromSeconds(30);
});

// :6004 — Reranker
builder.Services.AddHttpClient("Reranker", c =>
{
    c.BaseAddress = Url("RerankerUrl", "http://localhost:6004");
    c.Timeout = TimeSpan.FromSeconds(30);
});

// :6006 — Guardrails (input + output)
builder.Services.AddHttpClient("Guardrails", c =>
{
    c.BaseAddress = Url("GuardrailsUrl", "http://localhost:6006");
    c.Timeout = TimeSpan.FromSeconds(10);
});

// :6007 — Late Chunking (contextual embed)
builder.Services.AddHttpClient("LateChunking", c =>
{
    c.BaseAddress = Url("LateChunkingUrl", "http://localhost:6007");
    c.Timeout = TimeSpan.FromSeconds(120);  // documents longs
});

// :6000 — Text Extractor (PDF / DOCX → texte)
builder.Services.AddHttpClient("TextExtractor", c =>
{
    c.BaseAddress = Url("TextExtractorUrl", "http://localhost:6000");
    c.Timeout = TimeSpan.FromSeconds(60);
});

// :6001 — Text Splitter
builder.Services.AddHttpClient("TextSplitter", c =>
{
    c.BaseAddress = Url("TextSplitterUrl", "http://localhost:6001");
    c.Timeout = TimeSpan.FromSeconds(30);
});

// :6005 — LLM
builder.Services.AddHttpClient("LLM", c =>
{
    c.BaseAddress = Url("LLMUrl", "http://localhost:6005");
    c.Timeout = TimeSpan.FromSeconds(30);
});

// ── Low-confidence notifier ───────────────────────────────────────────────────
// HttpLowConfidenceNotifier envoie un email/webhook ; impl à fournir.
builder.Services.AddHttpClient<HttpLowConfidenceNotifier>(c =>
{
    c.BaseAddress = Url("NotificationUrl", "http://localhost:5006");
    c.Timeout = TimeSpan.FromSeconds(8);
});
builder.Services.AddScoped<ILowConfidenceNotifier>(
    sp => sp.GetRequiredService<HttpLowConfidenceNotifier>());

// ── Services métier ───────────────────────────────────────────────────────────
builder.Services.AddScoped<IntelAIClient>();
builder.Services.AddScoped<PipelineService>();

// ── MVC + form data (pour /pipeline/ingest) ───────────────────────────────────
builder.Services.AddControllers();

// ── App ───────────────────────────────────────────────────────────────────────
var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "MonRAG Orchestrator V1");
        c.RoutePrefix = "swagger";
    });
}

app.MapControllers();
app.Run();