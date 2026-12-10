namespace backend.Services;

public sealed record EmailMessage(
    string Recipient,
    string Subject,
    string TextBody,
    string HtmlBody);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
