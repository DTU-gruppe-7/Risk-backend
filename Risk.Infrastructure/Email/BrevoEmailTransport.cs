using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using Risk.Application.Interfaces;

namespace Risk.Infrastructure.Email;

/// <summary>
/// Sender via Brevos HTTP-API. HTTPS på port 443, fordi universitetsnettet blokerer SMTP på 587 og 465.
/// Brevo kræver ikke et eget domæne, kun en verificeret afsenderadresse.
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
            // Brevos fejltekst siger fx, at afsenderen ikke er verificeret, eller at IP'en ikke er godkendt.
            // Den indeholder ikke modtagerens adresse.
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException(
                $"Brevo answered {(int)response.StatusCode}: {body[..Math.Min(body.Length, 300)]}",
                inner: null, response.StatusCode);
        }
    }
}
