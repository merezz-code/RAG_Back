using MonRAG.Orchestrator.Services;
using MonRAG.Shared.HttpClients;
using MonRAG.Shared.Interfaces;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "MonRAG Orchestrator", Version = "v1" });
});

var intelConfig = builder.Configuration.GetSection("IntelServices");

// ─── Fix : Enregistrer IntelAIClient directement ────
builder.Services.AddHttpClient<IntelAIClient>(client =>
{
    client.BaseAddress = new Uri(intelConfig["EmbeddingUrl"] ?? "http://localhost:6002");
});

// Aussi enregistrer l'interface
builder.Services.AddScoped<IIntelAIClient, IntelAIClient>();

// Enregistrer les clients HTTP par service
builder.Services.AddHttpClient("embeddings", client =>
    client.BaseAddress = new Uri(intelConfig["EmbeddingUrl"] ?? "http://localhost:6002"));

builder.Services.AddHttpClient("retriever", client =>
    client.BaseAddress = new Uri(intelConfig["RetrieverUrl"] ?? "http://localhost:6003"));

builder.Services.AddHttpClient("reranker", client =>
    client.BaseAddress = new Uri(intelConfig["RerankerUrl"] ?? "http://localhost:6004"));

builder.Services.AddHttpClient("extractor", client =>
    client.BaseAddress = new Uri(intelConfig["TextExtractorUrl"] ?? "http://localhost:6000"));

builder.Services.AddHttpClient("splitter", client =>
    client.BaseAddress = new Uri(intelConfig["TextSplitterUrl"] ?? "http://localhost:6001"));

builder.Services.AddScoped<PipelineService>();
builder.Services.AddControllers();

builder.WebHost.UseUrls("http://localhost:5003");

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "MonRAG Orchestrator V1");
    c.RoutePrefix = "swagger";
});

app.MapControllers();

Console.WriteLine("✅ Orchestrator démarré sur http://localhost:5003");
Console.WriteLine("✅ Swagger sur http://localhost:5003/swagger");

app.Run();