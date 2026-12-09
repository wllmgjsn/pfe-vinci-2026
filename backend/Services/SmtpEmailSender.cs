using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Options;

namespace backend.Services;

public sealed class SmtpEmailSender(IOptions<SmtpEmailOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var smtpOptions = options.Value;
        using var email = new MailMessage
        {
            From = new MailAddress(smtpOptions.FromAddress, smtpOptions.FromName, Encoding.UTF8),
            Subject = message.Subject,
            SubjectEncoding = Encoding.UTF8
        };
        email.To.Add(new MailAddress(message.Recipient));
        // Plain text first, then HTML: mail clients show the last version they support.
        email.AlternateViews.Add(
            AlternateView.CreateAlternateViewFromString(message.TextBody, Encoding.UTF8, "text/plain"));
        email.AlternateViews.Add(
            AlternateView.CreateAlternateViewFromString(message.HtmlBody, Encoding.UTF8, "text/html"));

        using var smtp = new SmtpClient(smtpOptions.Host, smtpOptions.Port)
        {
            EnableSsl = smtpOptions.EnableSsl,
            UseDefaultCredentials = false,
            Timeout = smtpOptions.TimeoutMilliseconds
        };
        if (!string.IsNullOrWhiteSpace(smtpOptions.Username))
        {
            smtp.Credentials = new NetworkCredential(smtpOptions.Username, smtpOptions.Password);
        }

        await smtp.SendMailAsync(email, cancellationToken);
    }
}