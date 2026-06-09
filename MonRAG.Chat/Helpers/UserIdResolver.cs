// MonRAG.Shared/Helpers/UserIdResolver.cs
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;

namespace MonRAG.Shared.Helpers;

public static class UserIdResolver
{
    public static string Resolve(HttpContext context, IMemoryCache cache)
    {
        // 1. Header explicite (priorité absolue)
        var headerUserId = context.Request.Headers["X-User-Id"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(headerUserId))
        {
            // Mémoriser pour les requêtes suivantes sans header
            cache.Set($"userid:{context.Connection.Id}", headerUserId,
                TimeSpan.FromHours(1));
            return headerUserId;
        }

        // 2. JWT claim
        var jwtUserId = context.User.FindFirst("username")?.Value
                     ?? context.User.FindFirst("sub")?.Value;
        if (!string.IsNullOrWhiteSpace(jwtUserId))
            return jwtUserId;

        // 3. Cache par connection (évite le changement d'ID entre requêtes)
        if (cache.TryGetValue($"userid:{context.Connection.Id}", out string? cached)
            && !string.IsNullOrWhiteSpace(cached))
            return cached!;

        // 4. Fallback IP stable
        return context.Connection.RemoteIpAddress?.ToString() ?? "anonymous";
    }
}