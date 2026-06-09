
using MonRAG.Reporting.DTOs;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Dapper;
using Npgsql;

namespace MonRAG.Reporting.Services;


public interface IBugReportService
{
    Task<BugReportResponse> CreateAsync(BugReportRequest request);
    Task<BugReportResponse?> GetByIdAsync(Guid id);
}


// MonRAG.Reporting/Services/BugReportService.cs



/// <summary>
/// Orchestrates bug report persistence + Jira ticket creation.
/// </summary>
public class BugReportService : IBugReportService
{
    private readonly string _connStr;
    private readonly IJiraService _jira;

    public BugReportService(IConfiguration config, IJiraService jira)
    {
        _connStr = config.GetConnectionString("PostgresDB")
            ?? throw new InvalidOperationException("PostgresDB connection string missing.");
        _jira = jira;
    }

    public async Task<BugReportResponse> CreateAsync(BugReportRequest request)
    {
        var reportId = Guid.NewGuid();

        // 1. Persist locally first (audit trail, always succeeds even if Jira is down)
        const string insertSql = """
            INSERT INTO bug_reports
              (id, turn_id, conversation_id, question, answer, description,
               user_agent, ip_address, page_url, reported_at, jira_key, status)
            VALUES
              (@Id, @TurnId, @ConversationId, @Question, @Answer, @Description,
               @UserAgent, @IpAddress, @PageUrl, @ReportedAt, NULL, 'pending')
            RETURNING id;
            """;

        await using var conn = new NpgsqlConnection(_connStr);
        await conn.ExecuteAsync(insertSql, new
        {
            Id = reportId,
            request.TurnId,
            request.ConversationId,
            request.Question,
            request.Answer,
            request.Description,
            request.UserAgent,
            request.IpAddress,
            request.PageUrl,
            request.ReportedAt,
        });

        // 2. Create Jira ticket
        var jiraResult = await _jira.CreateTicketAsync(new JiraTicketRequest
        {
            Summary = $"[MonRAG Bug] {request.Description.Truncate(80)}",
            Description = BuildJiraDescription(request, reportId),
            Labels = ["monrag", "user-report", "auto"],
            Priority = "Medium",
        });

        // 3. Update local record with Jira key
        const string updateSql = """
            UPDATE bug_reports
               SET jira_key = @JiraKey,
                   status   = @Status
             WHERE id = @Id;
            """;

        await conn.ExecuteAsync(updateSql, new
        {
            Id = reportId,
            JiraKey = jiraResult.Key,
            Status = jiraResult.Success ? "reported" : "jira_failed",
        });

        return new BugReportResponse
        {
            ReportId = reportId,
            JiraKey = jiraResult.Key,
            JiraUrl = jiraResult.Url,
            Success = jiraResult.Success,
            Error = jiraResult.Error,
        };
    }

    public async Task<BugReportResponse?> GetByIdAsync(Guid id)
    {
        const string sql = """
            SELECT id, jira_key, status
              FROM bug_reports
             WHERE id = @Id;
            """;

        await using var conn = new NpgsqlConnection(_connStr);
        var row = await conn.QuerySingleOrDefaultAsync(sql, new { Id = id });
        if (row is null) return null;

        return new BugReportResponse
        {
            ReportId = row.id,
            JiraKey = row.jira_key,
            Success = row.status == "reported",
        };
    }

    private static string BuildJiraDescription(BugReportRequest r, Guid reportId) => $"""
        *Rapport automatique MonRAG*

        || Champ || Valeur ||
        | Report ID | {reportId} |
        | Turn ID | {r.TurnId} |
        | Conversation ID | {r.ConversationId ?? "—"} |
        | Date | {r.ReportedAt:u} |
        | URL | {r.PageUrl ?? "—"} |
        | User-Agent | {r.UserAgent ?? "—"} |

        h3. Question posée
        {r.Question}

        h3. Réponse fournie
        {r.Answer}

        h3. Description du problème
        {r.Description}
        """;
}



// MonRAG.Reporting/Services/JiraService.cs
// Uses Jira REST API v3 with Basic Auth (email + API token).
// Swap for MCPJiraService later once MCP is wired.


// Extension helper — keeps BugReportService clean
public static class StringExtensions
{
    public static string Truncate(this string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";
}