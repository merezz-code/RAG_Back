using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using MonRAG.Ingestion.Data;
using MonRAG.Ingestion.Services;
using MonRAG.Shared.Models;

var builder = WebApplication.CreateBuilder(args);

// ── Controllers ──────────────────────────────────
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "MonRAG Ingestion", Version = "v1" });

    // ✅ JsonSchemaType enum pour OpenApi 2.0
    c.MapType<IFormFile>(() => new OpenApiSchema
    {
        Type = JsonSchemaType.String,
        Format = "binary"
    });
});
// ── PostgreSQL ───────────────────────────────────
builder.Services.AddDbContext<IngestionDbContext>(options =>
    options.UseNpgsql(
        builder.Configuration.GetConnectionString("DefaultConnection")));

// ── Qdrant Config ────────────────────────────────
builder.Services.Configure<QdrantConfig>(
    builder.Configuration.GetSection("Qdrant"));

// ── HTTP Clients Python ──────────────────────────
var pythonServices = builder.Configuration.GetSection("PythonServices");

builder.Services.AddHttpClient("TextExtractor", client =>
    client.BaseAddress = new Uri(pythonServices["TextExtractor"]!));

builder.Services.AddHttpClient("TextSplitter", client =>
    client.BaseAddress = new Uri(pythonServices["TextSplitter"]!));

builder.Services.AddHttpClient("Embedding", client =>
    client.BaseAddress = new Uri(pythonServices["Embedding"]!));
builder.Services.AddHttpClient("Qdrant");

// ── Services ─────────────────────────────────────
builder.Services.AddScoped<IQdrantService, QdrantService>();
builder.Services.AddScoped<IIngestionService, IngestionService>();

// ── CORS ─────────────────────────────────────────
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
        policy.WithOrigins("http://localhost:5173", "http://localhost:5000")
              .AllowAnyHeader()
              .AllowAnyMethod());
});
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(5);
    options.Limits.RequestHeadersTimeout = TimeSpan.FromMinutes(5);
});


builder.WebHost.UseUrls("http://localhost:5001");

var app = builder.Build();

// ── Migration auto ───────────────────────────────
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<IngestionDbContext>();
    db.Database.Migrate();

    // Créer collection Qdrant si nécessaire
    var qdrant = scope.ServiceProvider.GetRequiredService<IQdrantService>();
    await qdrant.CreateCollectionIfNotExistsAsync();
}


app.UseSwagger();
app.UseSwaggerUI(c =>
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "MonRAG Ingestion V1"));

app.UseCors("AllowFrontend");
app.MapControllers();

Console.WriteLine("✅ Ingestion : http://localhost:5001");
app.Run();