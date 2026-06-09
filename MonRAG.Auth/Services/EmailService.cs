namespace MonRAG.Auth.Services;

/// <summary>
/// Valide qu'un email appartient à un domaine autorisé.
/// Configuré via Auth:AllowedEmailDomains dans appsettings.json.
/// Liste vide = tous les domaines acceptés (mode dev).
/// </summary>
public class EmailDomainService(IConfiguration config)
{
    private readonly HashSet<string> _allowed =
        (config.GetSection("Auth:AllowedEmailDomains").Get<string[]>() ?? [])
        .Select(d => d.Trim().ToLower())
        .ToHashSet();

    public bool IsAllowed(string email)
    {
        if (_allowed.Count == 0) return true;          // aucune restriction configurée
        var domain = email.Split('@').LastOrDefault()?.ToLower();
        return domain is not null && _allowed.Contains(domain);
    }

    public string AllowedList => string.Join(", ", _allowed);
}