using Microsoft.IdentityModel.Tokens;
using MonRAG.Auth.Models;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace MonRAG.Auth.Services
{
    public class JwtService(IConfiguration config)
    {
        public string Generate(AppUser user)
        {
            var key = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(config["Jwt:Secret"]!));

            var claims = new List<Claim>
            {
                new("sub", user.Id.ToString()),
                new("email", user.Email),
                new("username", user.Username),
                new(ClaimTypes.Role, user.IsAdmin ? "Admin" : "User")  // ← AJOUT
            };

            var token = new JwtSecurityToken(
                issuer: config["Jwt:Issuer"],
                audience: config["Jwt:Audience"],
                claims: claims,
                expires: DateTime.UtcNow.AddHours(8),
                signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

            return new JwtSecurityTokenHandler().WriteToken(token);
        }
    }
}
