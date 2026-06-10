namespace Coeurva.Api.Services;

public interface IEmailService
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

public record EmailMessage(
    string To,
    string Subject,
    string HtmlBody,
    string? FromName  = null,
    string? FromEmail = null,
    string? ReplyTo   = null
);
