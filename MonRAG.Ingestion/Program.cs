using MonRAG.Ingestion.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "MonRAG Ingestion", Version = "v1" });
});

builder.Services.AddHttpClient<IngestionService>();
builder.Services.AddScoped<IngestionService>();
builder.Services.AddControllers();

// Port explicite
builder.WebHost.UseUrls("http://localhost:5001");

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "MonRAG Ingestion V1");
    c.RoutePrefix = "swagger";
});

app.UseRouting();
app.MapControllers();

Console.WriteLine("✅ Ingestion démarré sur http://localhost:5001");
Console.WriteLine("✅ Swagger sur http://localhost:5001/swagger");

app.Run();