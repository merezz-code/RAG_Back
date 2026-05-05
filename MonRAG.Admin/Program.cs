using MonRAG.Admin.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpClient<AdminService>();
builder.Services.AddScoped<AdminService>();
builder.Services.AddControllers();

var app = builder.Build();
app.MapControllers();
app.Run();