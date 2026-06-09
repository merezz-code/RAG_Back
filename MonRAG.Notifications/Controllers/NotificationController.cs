using Microsoft.AspNetCore.Mvc;
using MonRAG.Notification.Services;
using MonRAG.Notifications.Models;

namespace MonRAG.Notification.Controllers;

[ApiController]
[Route("api/v1/notifications")]
public class NotificationController : ControllerBase
{
    private readonly IEmailService _emailService;

    public NotificationController(
        IEmailService emailService)
    {
        _emailService = emailService;
    }

    [HttpPost("email")]
    public async Task<IActionResult> SendEmail(
        [FromBody] EmailRequest request)
    {
        var result =
            await _emailService.SendEmailAsync(request);

        if (!result.Success)
            return BadRequest(result);

        return Ok(result);
    }
}