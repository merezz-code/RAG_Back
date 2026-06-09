using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.MicrosoftAccount;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using MonRAG.Auth.Data;
using MonRAG.Auth.Services;
using System.Net;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// ── DB ─────────────────────────────────────────────────────────────────────
builder.Services.AddDbContext<AuthDbContext>(opt =>
    opt.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

// ── Services ───────────────────────────────────────────────────────────────
builder.Services.AddSingleton<JwtService>();
builder.Services.AddSingleton<PasswordPolicyService>();
builder.Services.AddScoped<EmailDomainService>();
builder.Services.AddScoped<EmailVerificationService>();

// ── Data Protection ────────────────────────────────────────────────────────
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(
        new DirectoryInfo(@"C:\MonRAG\DataProtection"))
    .SetApplicationName("MonRAG.Auth");

// ── ForwardedHeaders — CRITIQUE ────────────────────────────────────────────
// Auth tourne sur :5005 mais doit se croire sur :5000 (le Gateway)
// Ainsi le cookie de correlation est posé sur localhost:5000 côté navigateur
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor |
        ForwardedHeaders.XForwardedProto |
        ForwardedHeaders.XForwardedHost;
    // Vider les listes de réseaux connus par défaut (elles bloquent localhost)
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
    // Faire confiance uniquement au Gateway local
    options.KnownProxies.Add(IPAddress.Loopback);       // 127.0.0.1
    options.KnownProxies.Add(IPAddress.IPv6Loopback);   // ::1
});

// ── Auth ───────────────────────────────────────────────────────────────────
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        var key = builder.Configuration["Jwt:Secret"]!;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key))
        };
    })
    .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
    {
        options.Cookie.Name = "MonRAG.OAuth";
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.Cookie.HttpOnly = true;
        options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
        // NE PAS fixer de domaine — laisser ASP.NET utiliser le host apparent
        // après ForwardedHeaders (sera localhost:5000)
    })
    .AddGoogle(GoogleDefaults.AuthenticationScheme, options =>
    {
        options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.ClientId = builder.Configuration["OAuth:Google:ClientId"]!;
        options.ClientSecret = builder.Configuration["OAuth:Google:ClientSecret"]!;

        // ← Laisser VIDE — ASP.NET utilisera /signin-google par défaut
        // Le Gateway reroute /signin-google vers :5005
        options.CallbackPath = "/signin-google";

        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.CorrelationCookie.Domain = null; // ← AJOUTER cette ligne

        options.Events.OnRemoteFailure = context =>
        {
            Console.WriteLine("OAUTH ERROR: " + context.Failure?.Message);
            context.Response.Redirect("/login?error=" + Uri.EscapeDataString(context.Failure?.Message ?? "unknown"));
            context.HandleResponse();
            return Task.CompletedTask;
        };
    })
    .AddMicrosoftAccount(MicrosoftAccountDefaults.AuthenticationScheme, options =>
    {
        options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.ClientId = builder.Configuration["OAuth:Microsoft:ClientId"]!;
        options.ClientSecret = builder.Configuration["OAuth:Microsoft:ClientSecret"]!;
        options.CallbackPath = "/api/v1/auth/oauth/microsoft/callback";
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    });

builder.Services.AddAuthorization();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// ── Migration auto ─────────────────────────────────────────────────────────
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
    await db.Database.MigrateAsync();
}

// ── ORDRE MIDDLEWARE — CRITIQUE ────────────────────────────────────────────
// 1. ForwardedHeaders EN TOUT PREMIER — avant UseAuthentication
app.UseForwardedHeaders();

// 2. CookiePolicy avant Authentication
app.UseCookiePolicy(new CookiePolicyOptions
{
    MinimumSameSitePolicy = SameSiteMode.Lax
});

app.UseSwagger();
app.UseSwaggerUI();

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();