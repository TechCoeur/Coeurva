using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Coeurva.Api.Services;

public class GmailSmtpEmailService(
    IConfiguration configuration,
    ILogger<GmailSmtpEmailService> logger) : IEmailService
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        var gmailUser = configuration["GMAIL_USER"]
            ?? throw new InvalidOperationException("GMAIL_USER is not configured.");
        var appPassword = configuration["GMAIL_APP_PASSWORD"]
            ?? throw new InvalidOperationException("GMAIL_APP_PASSWORD is not configured.");

        var defaultFromName  = configuration["EMAIL_FROM_NAME"]  ?? "Coeurva";
        var defaultFromEmail = configuration["EMAIL_FROM_EMAIL"] ?? gmailUser;

        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(
            message.FromName  ?? defaultFromName,
            message.FromEmail ?? defaultFromEmail));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;

        if (message.ReplyTo is not null)
            mime.ReplyTo.Add(MailboxAddress.Parse(message.ReplyTo));

        var bodyBuilder = new BodyBuilder { HtmlBody = message.HtmlBody };
        foreach (var attachment in message.Attachments ?? [])
            bodyBuilder.Attachments.Add(attachment.FileName, attachment.Content, ContentType.Parse(attachment.ContentType));

        mime.Body = bodyBuilder.ToMessageBody();

        using var client = new SmtpClient();
        await client.ConnectAsync("smtp.gmail.com", 465, SecureSocketOptions.SslOnConnect, ct);
        await client.AuthenticateAsync(gmailUser, appPassword, ct);
        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(quit: true, ct);

        logger.LogInformation("Email sent via Gmail SMTP to {To} — subject: {Subject}", message.To, message.Subject);
    }
}
