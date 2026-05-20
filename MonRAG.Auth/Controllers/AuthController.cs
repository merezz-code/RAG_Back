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
    PasswordPolicyService policy) : ControllerBase
{
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest req)
    {
        if (await db.Users.AnyAsync(u => u.Email == req.Email))
            return Conflict(new { error = "Email déjà utilisé." });

        if (await db.Users.AnyAsync(u => u.Username == req.Username))
            return Conflict(new { error = "Nom d'utilisateur déjà pris." });

        var (valid, error) = policy.Validate(req.Password, []);
        if (!valid) return BadRequest(new { error });

        var hash = BCrypt.Net.BCrypt.HashPassword(req.Password);
        var user = new AppUser
        {
            Username = req.Username,
            Email = req.Email,
            PasswordHash = hash,
            MustChangePassword = false,
            PreviousPasswordHashes = [hash]
        };

        db.Users.Add(user);
        await db.SaveChangesAsync();

        return Ok(new AuthResponse(
            jwt.Generate(user),
            user.MustChangePassword,
            user.Username,
            user.Email,
            user.IsAdmin));
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest req)
    {
        var user = await db.Users
            .FirstOrDefaultAsync(u => u.Email == req.Email);

        if (user == null || !BCrypt.Net.BCrypt.Verify(req.Password, user.PasswordHash))
            return Unauthorized(new { error = "Email ou mot de passe incorrect." });

        return Ok(new AuthResponse(
            jwt.Generate(user),
            user.MustChangePassword,
            user.Username,
            user.Email,
            user.IsAdmin));
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest req)
    {
        var userId = User.FindFirstValue("sub");
        if (!Guid.TryParse(userId, out var guid))
            return Unauthorized();

        var user = await db.Users.FindAsync(guid);
        if (user == null) return NotFound();

        if (!BCrypt.Net.BCrypt.Verify(req.OldPassword, user.PasswordHash))
            return BadRequest(new { error = "Ancien mot de passe incorrect." });

        var (valid, error) = policy.Validate(req.NewPassword, user.PreviousPasswordHashes);
        if (!valid) return BadRequest(new { error });

        var newHash = BCrypt.Net.BCrypt.HashPassword(req.NewPassword);
        user.PasswordHash = newHash;
        user.PreviousPasswordHashes.Add(newHash);

        if (user.PreviousPasswordHashes.Count > 5)
            user.PreviousPasswordHashes.RemoveAt(0);

        user.MustChangePassword = false;
        await db.SaveChangesAsync();

        return Ok(new AuthResponse(
            jwt.Generate(user),
            user.MustChangePassword,
            user.Username,
            user.Email, user.IsAdmin));
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me()
    {
        var userId = User.FindFirstValue("sub");
        var user = await db.Users.FindAsync(Guid.Parse(userId!));
        if (user == null) return NotFound();
        return Ok(new { user.Id, user.Username, user.Email, user.MustChangePassword });
    }
}