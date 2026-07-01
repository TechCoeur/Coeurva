using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Google.Apis.Auth.OAuth2;
using MimeKit;

namespace Coeurva.Api.Services;

/// <summary>
/// Sends email via the Gmail REST API using a Google Workspace Service Account
/// with domain-wide delegation. Uses HTTPS (port 443) — no SMTP ports required.
///
/// Required env vars:
///   GMAIL_SERVICE_ACCOUNT_JSON  — full JSON key file contents (paste the entire file as one env var)
///   GMAIL_IMPERSONATE_USER      — the Workspace user to send as, e.g. hello@techcoeur.com
///
/// Optional:
///   EMAIL_FROM_NAME             — display name (default: "Coeurva")
/// </summary>
public class GmailOAuth2EmailService(
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<GmailOAuth2EmailService> logger) : IEmailService
{
    private const string GmailSendScope = "https://www.googleapis.com/auth/gmail.send";
    private const string GmailApiUrl    = "https://gmail.googleapis.com/gmail/v1/users/me/messages/send";

    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        var serviceAccountJson = configuration["GMAIL_SERVICE_ACCOUNT_JSON"]
            ?? throw new InvalidOperationException("GMAIL_SERVICE_ACCOUNT_JSON is not configured.");

        var impersonateUser = configuration["GMAIL_IMPERSONATE_USER"]
            ?? throw new InvalidOperationException("GMAIL_IMPERSONATE_USER is not configured.");

        var fromName  = message.FromName  ?? configuration["EMAIL_FROM_NAME"] ?? "Coeurva";
        var fromEmail = message.FromEmail ?? impersonateUser;

        // ── 1. Get OAuth2 access token via service account + domain-wide delegation ──
        using var keyStream = new MemoryStream(Encoding.UTF8.GetBytes(serviceAccountJson));
        var baseCredential  = ServiceAccountCredential.FromServiceAccountData(keyStream);

        var credential = new ServiceAccountCredential(
            new ServiceAccountCredential.Initializer(baseCredential.Id)
            {
                Scopes = [GmailSendScope],
                User   = impersonateUser,
                Key    = baseCredential.Key,
            });

        var accessToken = await credential.GetAccessTokenForRequestAsync(cancellationToken: ct);

        // ── 2. Build the MIME message with MimeKit ────────────────────────────────────
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(fromName, fromEmail));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;

        if (message.ReplyTo is not null)
            mime.ReplyTo.Add(MailboxAddress.Parse(message.ReplyTo));

        var bodyBuilder = new BodyBuilder { HtmlBody = message.HtmlBody };
        foreach (var attachment in message.Attachments ?? [])
            bodyBuilder.Attachments.Add(attachment.FileName, attachment.Content, ContentType.Parse(attachment.ContentType));

        mime.Body = bodyBuilder.ToMessageBody();

        // Serialise to RFC 2822 bytes then base64url-encode (Gmail API requirement)
        using var mimeStream = new MemoryStream();
        await mime.WriteToAsync(mimeStream, ct);
        var rawBase64 = Convert.ToBase64String(mimeStream.ToArray())
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

        // ── 3. POST to Gmail REST API ─────────────────────────────────────────────────
        var payload = JsonSerializer.Serialize(new { raw = rawBase64 });
        using var request = new HttpRequestMessage(HttpMethod.Post, GmailApiUrl);
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var response = await httpClient.SendAsync(request, ct);
        var body     = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            logger.LogError(
                "Gmail API returned {StatusCode} for email to {To}: {Body}",
                (int)response.StatusCode, message.To, body);

            throw new EmailException($"Gmail API error {(int)response.StatusCode}: {body}");
        }

        logger.LogInformation(
            "Email sent via Gmail API to {To} — subject: {Subject}",
            message.To, message.Subject);
    }
}
