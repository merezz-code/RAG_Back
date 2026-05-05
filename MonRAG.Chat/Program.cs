using MonRAG.Chat.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "MonRAG Chat", Version = "v1" });
});

builder.Services.AddHttpClient<ChatService>();
builder.Services.AddScoped<ChatService>();
builder.Services.AddControllers();

// Port explicite
builder.WebHost.UseUrls("http://localhost:5002");

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "MonRAG Chat V1");
    c.RoutePrefix = "swagger";
});

app.UseRouting();
app.MapControllers();

Console.WriteLine("✅ Chat démarré sur http://localhost:5002");
Console.WriteLine("✅ Swagger sur http://localhost:5002/swagger");

app.Run();