using Microsoft.AspNetCore.Authorization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "MonRAG Gateway", Version = "v1" });
});

builder.Services.AddControllers();

// ─── Fix : Ajouter IHttpClientFactory ───────────
builder.Services.AddHttpClient();

// HTTP Clients vers les microservices
builder.Services.AddHttpClient("orchestrator", client =>
{
    client.BaseAddress = new Uri("http://localhost:5003");
});

builder.Services.AddHttpClient("ingestion", client =>
{
    client.BaseAddress = new Uri("http://localhost:5001");
});
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAssertion(_ => true)
        .Build();
});

// CORS pour React
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowReact", policy =>
    {
        policy.WithOrigins(
                "http://localhost:3000",
                "http://localhost:5173",
                "http://localhost:4173"
              )
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

// YARP
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

builder.WebHost.UseUrls("http://localhost:5000");

var app = builder.Build();


app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "MonRAG Gateway V1");
    c.RoutePrefix = "swagger";
});

app.UseCors("AllowReact");
app.UseRouting();
app.MapControllers();     
app.MapReverseProxy();     

Console.WriteLine("✅ Gateway : http://localhost:5000");
Console.WriteLine("✅ Swagger : http://localhost:5000/swagger");

app.Run();