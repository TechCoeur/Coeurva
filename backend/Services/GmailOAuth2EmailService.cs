using Google.Apis.Auth.OAuth2;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Coeurva.Api.Services;

/// <summary>
/// Sends email via Gmail SMTP using a Google Workspace Service Account
/// with domain-wide delegation. No user interaction or token refresh required.
///
/// Required env vars:
///   GMAIL_SERVICE_ACCOUNT_JSON  — full JSON key file contents (paste the entire file as one env var)
///   GMAIL_IMPERSONATE_USER      — the Workspace user to send as, e.g. hello@techcoeur.com
///
/// Optional:
///   EMAIL_FROM_NAME             — display name (default: "Coeurva")
/// </summary>
public class GmailOAuth2EmailService(
    IConfiguration configuration,
    ILogger<GmailOAuth2EmailService> logger) : IEmailService
{
    private const string GmailSendScope = "https://mail.google.com/";

    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        var serviceAccountJson = configuration["GMAIL_SERVICE_ACCOUNT_JSON"]
            ?? throw new InvalidOperationException("GMAIL_SERVICE_ACCOUNT_JSON is not configured.");

        var impersonateUser = configuration["GMAIL_IMPERSONATE_USER"]
            ?? throw new InvalidOperationException("GMAIL_IMPERSONATE_USER is not configured.");

        var fromName = message.FromName
            ?? configuration["EMAIL_FROM_NAME"]
            ?? "Coeurva";

        var fromEmail = message.FromEmail ?? impersonateUser;

        // Build an OAuth2 access token for the impersonated user via domain-wide delegation
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(serviceAccountJson));
        var baseCredential = ServiceAccountCredential.FromServiceAccountData(stream);

        // Re-initialise with scopes + impersonation user
        var credential = new ServiceAccountCredential(
            new ServiceAccountCredential.Initializer(baseCredential.Id)
            {
                Scopes = [GmailSendScope],
                User   = impersonateUser,
                Key    = baseCredential.Key,
            });

        var accessToken = await credential.GetAccessTokenForRequestAsync(cancellationToken: ct);

        // Build the MIME message
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(fromName, fromEmail));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;

        if (message.ReplyTo is not null)
            mime.ReplyTo.Add(MailboxAddress.Parse(message.ReplyTo));

        mime.Body = new BodyBuilder { HtmlBody = message.HtmlBody }.ToMessageBody();

        // Send via Gmail SMTP with OAuth2 bearer token
        using var client = new SmtpClient();
        await client.ConnectAsync("smtp.gmail.com", 465, SecureSocketOptions.SslOnConnect, ct);
        await client.AuthenticateAsync(new SaslMechanismOAuth2(impersonateUser, accessToken), ct);
        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(quit: true, ct);

        logger.LogInformation(
            "Email sent via Gmail OAuth2 to {To} — subject: {Subject}",
            message.To, message.Subject);
    }
}
