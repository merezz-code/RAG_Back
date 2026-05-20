
    namespace MonRAG.Gateway.Middleware;

    public class UserIdForwardMiddleware
    {
        private readonly RequestDelegate _next;

        public UserIdForwardMiddleware(RequestDelegate next) => _next = next;

        public async Task InvokeAsync(HttpContext context)
        {
            // Déjà présent → on respecte
            if (!context.Request.Headers.ContainsKey("X-User-Id"))
            {
                // 1. Depuis le claim JWT
                var claim = context.User.FindFirst("username")
                         ?? context.User.FindFirst("sub");
                if (claim != null)
                {
                    context.Request.Headers["X-User-Id"] = claim.Value;
                }
                // 2. Décodage manuel JWT si middleware auth n'a pas tourné
                else if (context.Request.Headers.TryGetValue("Authorization", out var auth))
                {
                    var userId = DecodeUsernameFromJwt(auth.ToString());
                    if (userId != null)
                        context.Request.Headers["X-User-Id"] = userId;
                }
            }

            await _next(context);
        }

        private static string? DecodeUsernameFromJwt(string authHeader)
        {
            try
            {
                var token = authHeader.Replace("Bearer ", "").Trim();
                var parts = token.Split('.');
                if (parts.Length != 3) return null;

                var payload = parts[1].PadRight(
                    parts[1].Length + (4 - parts[1].Length % 4) % 4, '=');
                var json = System.Text.Encoding.UTF8.GetString(
                    Convert.FromBase64String(payload));

                using var doc = System.Text.Json.JsonDocument.Parse(json);
                return doc.RootElement.TryGetProperty("username", out var u)
                    ? u.GetString() : null;
            }
            catch { return null; }
        }
    }

