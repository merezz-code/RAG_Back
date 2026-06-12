using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using MonRAG.Ingestion.Data;
using MonRAG.Ingestion.Services;
using MonRAG.Shared.HttpClients;
using MonRAG.Shared.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "MonRAG Ingestion", Version = "v1" });
    c.MapType<IFormFile>(() => new OpenApiSchema
    {
        Type = JsonSchemaType.String,
        Format = "binary"
    });
});

// PostgreSQL
builder.Services.AddDbContext<IngestionDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection"))
           .ConfigureWarnings(w =>
               w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics
                   .RelationalEventId.PendingModelChangesWarning)
           )
);

// Qdrant Config
builder.Services.Configure<QdrantConfig>(builder.Configuration.GetSection("Qdrant"));

// HTTP Clients Python
var pythonServices = builder.Configuration.GetSection("PythonServices");
builder.Services.AddHttpClient("TextExtractor", c => c.BaseAddress = new Uri(pythonServices["TextExtractor"]!));
builder.Services.AddHttpClient("TextSplitter", c => c.BaseAddress = new Uri(pythonServices["TextSplitter"]!));
builder.Services.AddHttpClient("Embedding", c => {
    c.BaseAddress = new Uri(pythonServices["Embedding"]!);
    c.Timeout = TimeSpan.FromSeconds(300);
});
builder.Services.AddHttpClient("LateChunking", c => {
    c.BaseAddress = new Uri(pythonServices["LateChunking"]!);
    c.Timeout = TimeSpan.FromSeconds(300);
});

builder.Services.AddHttpClient("Qdrant");

// Crawler HTTP pour les URLs externes
builder.Services.AddHttpClient("Crawler", c =>
{
    c.Timeout = TimeSpan.FromSeconds(30);
    c.DefaultRequestHeaders.Add("User-Agent", "MonRAG-Crawler/1.0");
});

// Services
builder.Services.AddScoped<IQdrantService, QdrantService>();
builder.Services.AddScoped<IIngestionService, IngestionService>();
builder.Services.AddScoped<IntelAIClient>();
// ── HTTP Client pour le crawl web ─────────────────────────────────────────
builder.Services.AddHttpClient("WebCrawler", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    // Suit les redirections automatiquement (comportement par défaut)
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    AllowAutoRedirect = true,
    MaxAutomaticRedirections = 5,
    // Accepte les certificats auto-signés en dev — à retirer en prod
    ServerCertificateCustomValidationCallback =
        HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
});

// ── Service Liens ─────────────────────────────────────────────────────────
builder.Services.AddScoped<ILinkIngestionService, LinkIngestionService>();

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

// ── Initialisation DB + Qdrant ───────────────────────────────────────────────
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<IngestionDbContext>();

    try
    {
        // Applique toutes les migrations en attente
        await db.Database.MigrateAsync();
        Console.WriteLine("✅ Base de données migrée avec succès");
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "⚠️ Migration échouée — tentative EnsureCreated");

        // Fallback : crée les tables si elles n'existent pas (sans migrations)
        await db.Database.EnsureCreatedAsync();
    }

    try
    {
        var qdrant = scope.ServiceProvider.GetRequiredService<IQdrantService>();
        await qdrant.CreateCollectionIfNotExistsAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "⚠️ Qdrant indisponible au démarrage");
    }
}

app.UseSwagger();
app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "MonRAG Ingestion V1"));
app.UseCors("AllowFrontend");
app.MapControllers();

Console.WriteLine("✅ Ingestion : http://localhost:5001");
app.Run();