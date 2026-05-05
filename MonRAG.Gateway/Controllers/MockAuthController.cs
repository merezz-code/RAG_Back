using Microsoft.AspNetCore.Mvc;

namespace MonRAG.Gateway.Controllers;

[ApiController]
public class MockAuthController : ControllerBase
{
    // Mock Keycloak token endpoint
    [HttpPost("/realms/fake/protocol/openid-connect/token")]
    public IActionResult GetToken()
    {
        return Ok(new
        {
            access_token = "mock-token-dev",
            token_type = "Bearer",
            expires_in = 3600,
            refresh_token = "mock-refresh-token"
        });
    }

    // Mock Keycloak userinfo
    [HttpGet("/realms/fake/protocol/openid-connect/userinfo")]
    public IActionResult GetUserInfo()
    {
        return Ok(new
        {
            sub = "dev-user",
            name = "Dev User",
            email = "dev@monrag.com",
            preferred_username = "devuser",
            realm_access = new
            {
                roles = new[] { "admin", "user" }
            }
        });
    }

    // Mock Keycloak discovery
    [HttpGet("/realms/fake/.well-known/openid-configuration")]
    public IActionResult GetDiscovery()
    {
        var baseUrl = $"{Request.Scheme}://{Request.Host}";
        return Ok(new
        {
            issuer = $"{baseUrl}/realms/fake",
            authorization_endpoint = $"{baseUrl}/realms/fake/protocol/openid-connect/auth",
            token_endpoint = $"{baseUrl}/realms/fake/protocol/openid-connect/token",
            userinfo_endpoint = $"{baseUrl}/realms/fake/protocol/openid-connect/userinfo",
            end_session_endpoint = $"{baseUrl}/realms/fake/protocol/openid-connect/logout"
        });
    }
}