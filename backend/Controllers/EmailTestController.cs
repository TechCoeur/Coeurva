using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/email")]
public class EmailTestController(IEmailService emailService, IConfiguration configuration) : ControllerBase
{
    /// <summary>
    /// Sends a test email. Only available outside production.
    /// POST /api/email/test
    /// Body: { "to": "you@example.com" }   (optional — defaults to EMAIL_TEST_TO or the impersonate user)
    /// </summary>
    [HttpPost("test")]
    [AllowAnonymous]
    public async Task<IActionResult> SendTest([FromBody] EmailTestRequest? request, CancellationToken ct)
    {
        var env = configuration["ASPNETCORE_ENVIRONMENT"] ?? "Production";
        if (env.Equals("Production", StringComparison.OrdinalIgnoreCase))
            return NotFound();

        var to = request?.To
            ?? configuration["EMAIL_TEST_TO"]
            ?? configuration["GMAIL_IMPERSONATE_USER"];

        if (string.IsNullOrWhiteSpace(to))
            return BadRequest(new { error = "Provide a 'to' address in the request body or set EMAIL_TEST_TO." });

        await emailService.SendAsync(new EmailMessage(
            To:       to,
            Subject:  "Coeurva — email test",
            HtmlBody: $"""
                       <p>Hi,</p>
                       <p>This is a test email from <strong>Coeurva</strong>.</p>
                       <p>Provider: <code>{configuration["EMAIL_PROVIDER"] ?? "resend"}</code><br/>
                       Sent at: <code>{DateTime.UtcNow:O}</code></p>
                       <p>If you received this, the mailer is working correctly.</p>
                       """
        ), ct);

        return Ok(new { message = $"Test email sent to {to}." });
    }
}

public record EmailTestRequest(string To);
