using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using System.Threading.RateLimiting;
using Yarp.ReverseProxy.Transforms;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Auth JWT pour lire le username du token
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Secret"]!)),
            ValidateIssuer = false,
            ValidateAudience = false,
            NameClaimType = "username",
        };
    });


builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowReact", policy =>
        policy.WithOrigins("http://localhost:3000", "http://localhost:5173")
              .AllowAnyHeader().AllowAnyMethod().AllowCredentials());
});

builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = 100 * 1024 * 1024);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 100 * 1024 * 1024);
static string? ExtractUsernameFromToken(string token)
{
    try
    {
        var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
        if (!handler.CanReadToken(token)) return null;
        var jwt = handler.ReadJwtToken(token);
        return jwt.Claims.FirstOrDefault(c => c.Type == "username")?.Value
            ?? jwt.Claims.FirstOrDefault(c => c.Type == "sub")?.Value;
    }
    catch { return null; }
}
// YARP — un seul appel
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddTransforms(context =>
    {
        if (context.Route.ClusterId == "auth-cluster")
        {
            // Méthode qui existe dans toutes les versions de YARP
            context.AddRequestHeader("X-Forwarded-Host", "localhost:5000", append: false);
            context.AddRequestHeader("X-Forwarded-Proto", "http", append: false);                                                                             
        }
        context.AddRequestTransform(async transformContext =>
        {
            var httpContext = transformContext.HttpContext;
            var userId = httpContext.Request.Headers["X-User-Id"].FirstOrDefault();

            if (string.IsNullOrEmpty(userId))
                userId = httpContext.User.FindFirst("username")?.Value
                      ?? httpContext.User.FindFirst("sub")?.Value;

            if (string.IsNullOrEmpty(userId))
                userId = httpContext.Request.Headers["Authorization"].FirstOrDefault()
                             ?.Replace("Bearer ", "") is { Length: > 0 } token
                         ? ExtractUsernameFromToken(token)
                         : null;

            if (!string.IsNullOrEmpty(userId))
            {
                transformContext.ProxyRequest.Headers.Remove("X-User-Id");
                transformContext.ProxyRequest.Headers.Add("X-User-Id", userId);
            }
            
        });
       
    })
    .ConfigureHttpClient((context, handler) =>
    {
        // Pour le cluster auth : ne PAS suivre les redirections
        // Le 302 OAuth doit être retourné tel quel au navigateur
        if (context.ClusterId == "auth-cluster")
        {
            handler.AllowAutoRedirect = false;
        }

        handler.PooledConnectionLifetime = TimeSpan.FromMinutes(10);
        handler.PooledConnectionIdleTimeout = TimeSpan.FromMinutes(10);
        handler.ResponseDrainTimeout = TimeSpan.FromMinutes(10);
    });

// Rate Limiter Enterprise
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.StatusCode = 429;
        await context.HttpContext.Response.WriteAsync("Too many requests", token);
    };

    options.AddPolicy("fixed", httpContext =>
    {
        // Priorité user JWT
        var userId =
            httpContext.User.FindFirst("username")?.Value
            ?? httpContext.Request.Headers["X-User-Id"].FirstOrDefault()
            ?? httpContext.Connection.RemoteIpAddress?.ToString()
            ?? "anonymous";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: userId,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 1000, // 100 requêtes
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 10,
                AutoReplenishment = true
            });
    });
    options.AddPolicy("chat-policy", httpContext =>
    {
        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.User.Identity?.Name ?? "anon",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 2
            });
    });
});

builder.WebHost.UseUrls("http://localhost:5000");

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI(c => { c.RoutePrefix = "swagger"; });

app.UseCors("AllowReact");

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();


app.MapControllers();

app.MapReverseProxy()
   .RequireRateLimiting("fixed");

app.Run();