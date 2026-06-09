using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.MicrosoftAccount;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MonRAG.Auth.Data;
using MonRAG.Auth.DTOs;
using MonRAG.Auth.Models;
using MonRAG.Auth.Services;
using System.Security.Claims;

namespace MonRAG.Auth.Controllers;

[ApiController]
[Route("api/v1/auth")]
public class AuthController(
    AuthDbContext db,
    JwtService jwt,
    PasswordPolicyService policy,
    EmailDomainService emailDomain,
    EmailVerificationService emailVerification) : ControllerBase
{
    // ─── OAuth2 (inchangé) ─────────────────────────────────────────────────

    [HttpGet("oauth/{provider}")]
    public IActionResult OAuthLogin(string provider, [FromQuery] string? returnUrl = "/")
    {
        var scheme = provider.ToLower() switch
        {
            "google" => GoogleDefaults.AuthenticationScheme,
            "microsoft" => MicrosoftAccountDefaults.AuthenticationScheme,
            _ => null
        };
        if (scheme is null)
            return BadRequest(new { error = "Provider non supporté." });

        var properties = new AuthenticationProperties
        {
            RedirectUri = "/api/v1/auth/oauth/" + provider + "/callback"
        };
        return Challenge(properties, scheme);
    }

    [HttpGet("oauth/{provider}/callback")]
    public async Task<IActionResult> OAuthCallback(string provider)
    {
        var scheme = provider.ToLower() switch
        {
            "google" => GoogleDefaults.AuthenticationScheme,
            "microsoft" => MicrosoftAccountDefaults.AuthenticationScheme,
            _ => null
        };
        if (scheme is null)
            return BadRequest(new { error = "Provider non supporté." });

        var result = await HttpContext.AuthenticateAsync(scheme);
        if (!result.Succeeded)
            return Unauthorized(new { error = "Authentification OAuth échouée." });

        var email = result.Principal?.FindFirstValue(ClaimTypes.Email);
        var name = result.Principal?.FindFirstValue(ClaimTypes.Name) ?? "";
        var oauthSub = result.Principal?.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

        if (string.IsNullOrEmpty(email))
            return Unauthorized(new { error = "Email non fourni par le provider OAuth." });

        if (!emailDomain.IsAllowed(email))
            return Unauthorized(new { error = $"Domaine non autorisé. Acceptés : {emailDomain.AllowedList}" });

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (user is null)
        {
            var baseUsername = name.Replace(" ", ".").ToLower();
            var username = await UniqueUsernameAsync(baseUsername);
            user = new AppUser
            {
                Username = username,
                Email = email,
                PasswordHash = "",
                MustChangePassword = false,
                OAuthProvider = provider,
                OAuthSub = oauthSub,
                EmailVerified = true,   // OAuth = email vérifié par le provider
                PreviousPasswordHashes = []
            };
            db.Users.Add(user);
        }
        else
        {
            user.OAuthProvider = provider;
            user.OAuthSub = oauthSub;
            user.EmailVerified = true;
        }

        await db.SaveChangesAsync();
        var token = jwt.Generate(user);

        return Redirect($"{GetFrontendBase()}/auth/callback?token={token}" +
                        $"&username={Uri.EscapeDataString(user.Username)}" +
                        $"&email={Uri.EscapeDataString(user.Email)}" +
                        $"&isAdmin={user.IsAdmin}");
    }

    // ─── Local Auth ────────────────────────────────────────────────────────

    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest req)
    {
        if (!emailDomain.IsAllowed(req.Email))
            return BadRequest(new { error = $"Domaine non autorisé. Acceptés : {emailDomain.AllowedList}" });

        if (await db.Users.AnyAsync(u => u.Email == req.Email))
            return Conflict(new { error = "Email déjà utilisé." });

        if (await db.Users.AnyAsync(u => u.Username == req.Username))
            return Conflict(new { error = "Nom d'utilisateur déjà pris." });

        var (valid, error) = policy.Validate(req.Password, []);
        if (!valid) return BadRequest(new { error });

        var hash = BCrypt.Net.BCrypt.HashPassword(req.Password);

        // Générer le token de vérification
        var verifToken = emailVerification.GenerateToken();

        var user = new AppUser
        {
            Username = req.Username,
            Email = req.Email,
            PasswordHash = hash,
            MustChangePassword = false,
            EmailVerified = false,
            EmailVerificationToken = verifToken,
            EmailVerificationExpiry = DateTime.UtcNow.AddHours(24),
            PreviousPasswordHashes = [hash]
        };

        db.Users.Add(user);
        await db.SaveChangesAsync();

        // Envoyer l'email de vérification
        try
        {
            await emailVerification.SendVerificationEmailAsync(user.Email, user.Username, verifToken);
        }
        catch
        {
            // Ne pas bloquer l'inscription si l'email échoue — on log dans le service
            // L'utilisateur pourra redemander un email via /resend-verification
        }

        return Ok(new
        {
            message = "Compte créé. Vérifiez votre boîte mail pour activer votre compte.",
            emailSent = true
        });
        // On ne retourne PAS de JWT ici — le compte doit être vérifié d'abord
    }

    [HttpGet("verify-email")]
    public async Task<IActionResult> VerifyEmail([FromQuery] string token)
    {
        var frontendBase = HttpContext.RequestServices
            .GetRequiredService<IConfiguration>()["Frontend:BaseUrl"] ?? "http://localhost:5173";

        if (string.IsNullOrEmpty(token))
            return Redirect($"{frontendBase}/login?verified=false&reason=missing");

        var user = await db.Users.FirstOrDefaultAsync(u => u.EmailVerificationToken == token);

        if (user is null)
            return Redirect($"{frontendBase}/login?verified=false&reason=invalid");

        if (user.EmailVerificationExpiry < DateTime.UtcNow)
            return Redirect($"{frontendBase}/login?verified=false&reason=expired");

        user.EmailVerified = true;
        user.EmailVerificationToken = null;
        user.EmailVerificationExpiry = null;
        await db.SaveChangesAsync();

        return Redirect($"{frontendBase}/login?verified=true");
    }

    [HttpPost("resend-verification")]
    public async Task<IActionResult> ResendVerification([FromBody] ResendVerificationRequest req)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == req.Email);

        // Toujours répondre OK pour éviter l'énumération d'emails
        if (user is null || user.EmailVerified)
            return Ok(new { message = "Si ce compte existe, un email a été envoyé." });

        var verifToken = emailVerification.GenerateToken();
        user.EmailVerificationToken = verifToken;
        user.EmailVerificationExpiry = DateTime.UtcNow.AddHours(24);
        await db.SaveChangesAsync();

        try
        {
            await emailVerification.SendVerificationEmailAsync(user.Email, user.Username, verifToken);
        }
        catch { /* loggé dans le service */ }

        return Ok(new { message = "Si ce compte existe, un email a été envoyé." });
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest req)
    {
        if (!emailDomain.IsAllowed(req.Email))
            return Unauthorized(new { error = "Domaine email non autorisé." });

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == req.Email);

        if (user is not null && string.IsNullOrEmpty(user.PasswordHash))
            return BadRequest(new { error = "Ce compte utilise OAuth. Connectez-vous via le provider d'origine." });

        if (user == null || !BCrypt.Net.BCrypt.Verify(req.Password, user.PasswordHash))
            return Unauthorized(new { error = "Email ou mot de passe incorrect." });

        // Bloquer si email non vérifié
        if (!user.EmailVerified)
            return Unauthorized(new
            {
                error = "Compte non activé. Vérifiez votre boîte mail.",
                code = "EMAIL_NOT_VERIFIED"
            });

        return Ok(new AuthResponse(jwt.Generate(user), user.MustChangePassword,
                                   user.Username, user.Email, user.IsAdmin));
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest req)
    {
        var userId = User.FindFirstValue("sub");
        if (!Guid.TryParse(userId, out var guid)) return Unauthorized();

        var user = await db.Users.FindAsync(guid);
        if (user == null) return NotFound();

        if (string.IsNullOrEmpty(user.PasswordHash))
            return BadRequest(new { error = "Compte OAuth — pas de mot de passe local à changer." });

        if (!BCrypt.Net.BCrypt.Verify(req.OldPassword, user.PasswordHash))
            return BadRequest(new { error = "Ancien mot de passe incorrect." });

        var (valid, error) = policy.Validate(req.NewPassword, user.PreviousPasswordHashes);
        if (!valid) return BadRequest(new { error });

        var newHash = BCrypt.Net.BCrypt.HashPassword(req.NewPassword);
        user.PasswordHash = newHash;
        user.PreviousPasswordHashes.Add(newHash);
        if (user.PreviousPasswordHashes.Count > 5) user.PreviousPasswordHashes.RemoveAt(0);
        user.MustChangePassword = false;
        await db.SaveChangesAsync();

        return Ok(new AuthResponse(jwt.Generate(user), user.MustChangePassword,
                                   user.Username, user.Email, user.IsAdmin));
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me()
    {
        var userId = User.FindFirstValue("sub");
        var user = await db.Users.FindAsync(Guid.Parse(userId!));
        if (user == null) return NotFound();
        return Ok(new
        {
            user.Id,
            user.Username,
            user.Email,
            user.MustChangePassword,
            user.OAuthProvider,
            user.EmailVerified
        });
    }

    // ─── Helpers ───────────────────────────────────────────────────────────

    private async Task<string> UniqueUsernameAsync(string base_)
    {
        var candidate = base_;
        var i = 1;
        while (await db.Users.AnyAsync(u => u.Username == candidate))
            candidate = $"{base_}{i++}";
        return candidate;
    }

    private string GetFrontendBase() =>
        HttpContext.RequestServices
                   .GetRequiredService<IConfiguration>()["Frontend:BaseUrl"] ?? "http://localhost:5173";
}