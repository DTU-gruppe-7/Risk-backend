using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using Risk.Application.Interfaces;

namespace Risk.Infrastructure.Email;

/// <summary>
/// Sends via Brevo's HTTP API. HTTPS on port 443, because the university network blocks SMTP on 587 and 465.
/// Brevo does not require its own domain, only a verified sender address.
/// </summary>
public sealed class BrevoEmailTransport(HttpClient http, IOptions<EmailOptions> options) : IEmailTransport
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var request = new HttpRequestMessage(HttpMethod.Post, "v3/smtp/email")
        {
            Content = JsonContent.Create(new
            {
                sender = new { name = settings.FromName, email = settings.FromAddress },
                to = new[] { new { email = message.To } },
                subject = message.Subject,
                htmlContent = message.HtmlBody,
                textContent = message.TextBody,
            }),
        };
        request.Headers.Add("api-key", settings.Brevo.ApiKey);
        request.Headers.Accept.ParseAdd("application/json");

        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // Brevo's error text says, for example, that the sender is not verified or that the IP is not approved.
            // It does not contain the recipient's address.
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException(
                $"Brevo answered {(int)response.StatusCode}: {body[..Math.Min(body.Length, 300)]}",
                inner: null, response.StatusCode);
        }
    }
}
