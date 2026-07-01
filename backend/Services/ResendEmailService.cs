using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Coeurva.Api.Services;

public class ResendEmailService(
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<ResendEmailService> logger) : IEmailService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        var apiKey = configuration["RESEND_API_KEY"]
            ?? throw new InvalidOperationException("RESEND_API_KEY is not configured.");

        var defaultFrom = configuration["EMAIL_FROM"] ?? "Coeurva <noreply@mail.coeurva.com>";

        var from = message.FromEmail is not null
            ? $"{message.FromName ?? "Coeurva"} <{message.FromEmail}>"
            : defaultFrom;

        var attachments = message.Attachments?.Select(a => new
        {
            filename = a.FileName,
            content  = Convert.ToBase64String(a.Content)
        }).ToArray();

        var payload = new
        {
            from    = from,
            to      = new[] { message.To },
            subject = message.Subject,
            html    = message.HtmlBody,
            reply_to = message.ReplyTo,
            attachments
        };

        var json    = JsonSerializer.Serialize(payload, JsonOptions);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
        request.Content = content;
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var response = await httpClient.SendAsync(request, ct);
        var body     = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            logger.LogError(
                "Resend API returned {StatusCode} for email to {To}: {Body}",
                (int)response.StatusCode, message.To, body);

            throw new EmailException($"Failed to send email: {(int)response.StatusCode}");
        }

        logger.LogInformation("Email sent to {To} — subject: {Subject}", message.To, message.Subject);
    }
}

public class EmailException(string message) : Exception(message);
