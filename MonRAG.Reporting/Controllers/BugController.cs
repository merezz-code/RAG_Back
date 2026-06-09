using Microsoft.AspNetCore.Mvc;
using MonRAG.Reporting.Services;
using MonRAG.Reporting.DTOs;

namespace MonRAG.Reporting.Controllers;

[ApiController]
[Route("api/v1/bugs")]
public class BugController : ControllerBase
{
    private readonly IBugReportService _bugService;
    private readonly ILogger<BugController> _logger;

    public BugController(IBugReportService bugService, ILogger<BugController> logger)
    {
        _bugService = bugService;
        _logger = logger;
    }

    /// <summary>
    /// POST /api/v1/bugs
    /// Creates a Jira ticket from a user bug report.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(BugReportResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> Create([FromBody] BugReportRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.TurnId))
            return BadRequest("TurnId is required.");

        if (string.IsNullOrWhiteSpace(request.Description))
            return BadRequest("Description is required.");

        // Enrich with server-side context
        request.UserAgent = Request.Headers.UserAgent.ToString();
        request.IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        request.ReportedAt = DateTimeOffset.UtcNow;

        var result = await _bugService.CreateAsync(request);

        if (!result.Success)
        {
            _logger.LogError("Jira ticket creation failed for turn {TurnId}: {Error}", request.TurnId, result.Error);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = result.Error });
        }

        _logger.LogInformation("Bug report created → Jira {Key} for turn {TurnId}", result.JiraKey, request.TurnId);
        return CreatedAtAction(nameof(GetById), new { id = result.ReportId }, result);
    }

    /// <summary>
    /// GET /api/v1/bugs/{id}
    /// Returns a single bug report (for audit trail).
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(BugReportResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id)
    {
        var report = await _bugService.GetByIdAsync(id);
        return report is null ? NotFound() : Ok(report);
    }
}