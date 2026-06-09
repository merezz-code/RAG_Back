
// MonRAG.Reporting/Services/IJiraService.cs

using MonRAG.Reporting.DTOs;


namespace MonRAG.Reporting.Services;

public interface IJiraService
{
    Task<JiraTicketResult> CreateTicketAsync(JiraTicketRequest request);
}
