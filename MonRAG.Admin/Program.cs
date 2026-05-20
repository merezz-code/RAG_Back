using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using MonRAG.Admin.Data;
using MonRAG.Admin.Services;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "MonRAG Admin", Version = "v1" });
});

// ── AUTHENTICATION JWT ─────────────────────────────────────
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        var secret = builder.Configuration["Jwt:Secret"];

        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException("❌ La clé JWT 'Jwt:Secret' n'est pas configurée dans appsettings.json");
        }

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
            ValidateIssuer = false,
            ValidateAudience = false,
            NameClaimType = "username",
            ClockSkew = TimeSpan.Zero
        };
    });

builder.Services.AddAuthorization();

// ── PostgreSQL ────────────────────────────────────────
builder.Services.AddDbContext<AdminDbContext>(options =>
    options.UseNpgsql(
        builder.Configuration.GetConnectionString("DefaultConnection")));

// ── Services ──────────────────────────────────────────
builder.Services.AddScoped<IPipelineConfigService, PipelineConfigService>();

// ── CORS ──────────────────────────────────────────────
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowGateway", policy =>
        policy.WithOrigins("http://localhost:5000", "http://localhost:5173", "http://localhost:5174")
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials());
});

builder.WebHost.UseUrls("http://localhost:5004");

var app = builder.Build();

// ── Migration auto ────────────────────────────────────
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
    db.Database.Migrate();
}

// ── Middleware ────────────────────────────────────────
app.UseSwagger();
app.UseSwaggerUI();

app.UseCors("AllowGateway");

app.UseAuthentication();   // ← Important
app.UseAuthorization();    // ← Important

app.MapControllers();

Console.WriteLine("✅ Admin API démarré sur : http://localhost:5004");
Console.WriteLine("✅ Swagger disponible sur : http://localhost:5004/swagger");

app.Run();