// MonRAG.Orchestrator/Program.cs — version complète corrigée

using Microsoft.OpenApi;
using MonRAG.Orchestrator.Services;
using MonRAG.Shared.HttpClients;
using MonRAG.Shared.Models;

var builder = WebApplication.CreateBuilder(args);

// ── Swagger ───────────────────────────────────────────────────────────────────
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "MonRAG Orchestrator", Version = "v1" }));

// ── Config sections ───────────────────────────────────────────────────────────
builder.Services.Configure<QdrantConfig>(
    builder.Configuration.GetSection("Qdrant"));
builder.Services.Configure<AzureOpenAIConfig>(
    builder.Configuration.GetSection("AzureOpenAI"));

// ── Memory cache ──────────────────────────────────────────────────────────────
builder.Services.AddMemoryCache();

// ── Typed HttpClient → MonRAG.Admin ───────────────────────────────────────────
builder.Services.AddHttpClient<PipelineConfigClient>(client =>
{
    client.BaseAddress = new Uri(
        builder.Configuration["IntelServices:AdminUrl"] ?? "http://localhost:5004");
    client.Timeout = TimeSpan.FromSeconds(5);
});

// ── Named HttpClients (services Python) ──────────────────────────────────────
var intel = builder.Configuration.GetSection("IntelServices");

builder.Services.AddHttpClient("Embedding", c =>
    c.BaseAddress = new Uri(intel["EmbeddingUrl"] ?? "http://localhost:6002"));

builder.Services.AddHttpClient("Retriever", c =>
    c.BaseAddress = new Uri(intel["RetrieverUrl"] ?? "http://localhost:6003"));

builder.Services.AddHttpClient("Reranker", c =>
    c.BaseAddress = new Uri(intel["RerankerUrl"] ?? "http://localhost:6004"));


builder.Services.AddHttpClient<HttpLowConfidenceNotifier>(client =>
{
    client.BaseAddress = new Uri(
        builder.Configuration["IntelServices:NotificationUrl"] ?? "http://localhost:5006");
    client.Timeout = TimeSpan.FromSeconds(8);
});


builder.Services.AddScoped<ILowConfidenceNotifier>(sp =>
    sp.GetRequiredService<HttpLowConfidenceNotifier>());

// ── IntelAIClient ─────────────────────────────────────────────────────────────
builder.Services.AddScoped<IntelAIClient>();

// ── Services métier ───────────────────────────────────────────────────────────
builder.Services.AddScoped<PipelineService>();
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