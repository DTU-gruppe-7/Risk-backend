using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using Microsoft.Extensions.Options;
using Risk.Application.Interfaces;

namespace Risk.Infrastructure.Email;

/// <summary>
/// Sends with SMTP without login or encryption. Local development only, against Mailpit, which catches every mail
/// and shows them at http://localhost:8025.
/// </summary>
public sealed class SmtpEmailTransport(IOptions<EmailOptions> options) : IEmailTransport
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var mail = new MailMessage
        {
            From = new MailAddress(settings.FromAddress, settings.FromName),
            Subject = message.Subject,
            SubjectEncoding = Encoding.UTF8,
            Body = message.TextBody,
            BodyEncoding = Encoding.UTF8,
        };
        mail.To.Add(message.To);
        mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(
            message.HtmlBody, Encoding.UTF8, MediaTypeNames.Text.Html));

        // SmtpClient is not thread-safe, so a new one is made per mail.
        using var client = new SmtpClient(settings.Smtp.Host, settings.Smtp.Port);
        await client.SendMailAsync(mail, cancellationToken);
    }
}
