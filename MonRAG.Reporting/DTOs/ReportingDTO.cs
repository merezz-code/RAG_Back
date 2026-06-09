namespace MonRAG.Reporting.DTOs;

public sealed class BugReportRequest
{
    public string TurnId { get; set; } = string.Empty;

    public string? ConversationId { get; set; }

    public string Question { get; set; } = string.Empty;

    public string Answer { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string? UserAgent { get; set; }

    public string? IpAddress { get; set; }

    public string? PageUrl { get; set; }

    public DateTimeOffset ReportedAt { get; set; }
}

public sealed class BugReportResponse
{
    public Guid ReportId { get; set; }

    public string? JiraKey { get; set; }

    public string? JiraUrl { get; set; }

    public bool Success { get; set; }

    public string? Error { get; set; }
}
public sealed class JiraTicketRequest
{
    public string Summary { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string[] Labels { get; set; } = [];

    public string Priority { get; set; } = "Medium";
}

public sealed class JiraTicketResult
{
    public bool Success { get; set; }

    public string? Id { get; set; }

    public string? Key { get; set; }

    public string? Url { get; set; }

    public string? Error { get; set; }
}

public sealed class BugReport
{
    public Guid Id { get; set; }

    public string TurnId { get; set; } = string.Empty;

    public string? ConversationId { get; set; }

    public string Question { get; set; } = string.Empty;

    public string Answer { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string? UserAgent { get; set; }

    public string? IpAddress { get; set; }

    public string? PageUrl { get; set; }

    public DateTime ReportedAt { get; set; }

    public string? JiraKey { get; set; }

    public string Status { get; set; } = "pending";
}