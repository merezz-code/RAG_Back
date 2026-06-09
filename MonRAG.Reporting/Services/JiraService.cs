
using MonRAG.Reporting.DTOs;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace MonRAG.Reporting.Services;

public class JiraService : IJiraService
{
    private readonly HttpClient _http;
    private readonly string _projectKey;
    private readonly string _baseUrl;

    public JiraService(HttpClient http, IConfiguration config)
    {
        _http = http;
        _baseUrl = config["Jira:BaseUrl"] ?? throw new InvalidOperationException("Jira:BaseUrl missing");
        _projectKey = config["Jira:ProjectKey"] ?? throw new InvalidOperationException("Jira:ProjectKey missing");

        var email = config["Jira:Email"] ?? throw new InvalidOperationException("Jira:Email missing");
        var token = config["Jira:ApiToken"] ?? throw new InvalidOperationException("Jira:ApiToken missing");

        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{email}:{token}"));
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public async Task<JiraTicketResult> CreateTicketAsync(JiraTicketRequest request)
    {
        var body = new
        {
            fields = new
            {
                project = new { key = _projectKey },
                summary = request.Summary,
                description = new
                {
                    type = "doc",
                    version = 1,
                    content = new[]
                    {
                        new
                        {
                            type    = "paragraph",
                            content = new[] { new { type = "text", text = request.Description } }
                        }
                    }
                },
                issuetype = new { name = "Bug" },
                priority = new { name = request.Priority },
                labels = request.Labels,
            }
        };

        var json = JsonSerializer.Serialize(body);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        try
        {
            var response = await _http.PostAsync($"{_baseUrl}/rest/api/3/issue", content);
            var raw = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                return new JiraTicketResult { Success = false, Error = $"Jira HTTP {(int)response.StatusCode}: {raw}" };

            using var doc = JsonDocument.Parse(raw);
            var key = doc.RootElement.GetProperty("key").GetString()!;
            var id = doc.RootElement.GetProperty("id").GetString()!;

            return new JiraTicketResult
            {
                Success = true,
                Key = key,
                Url = $"{_baseUrl}/browse/{key}",
                Id = id,
            };
        }
        catch (Exception ex)
        {
            return new JiraTicketResult { Success = false, Error = ex.Message };
        }
    }
}
