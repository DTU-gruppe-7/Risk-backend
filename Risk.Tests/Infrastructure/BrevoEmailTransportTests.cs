using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Risk.Application.Interfaces;
using Risk.Infrastructure.Email;

namespace Risk.Tests.Infrastructure;

public class BrevoEmailTransportTests
{
    private static readonly EmailOptions Options = new()
    {
        Provider = EmailOptions.BrevoProvider,
        FromAddress = "risk@example.com",
        FromName = "Risk",
        PublicUrl = "https://risk.test",
        Brevo = { ApiKey = "test-api-key" },
    };

    private static readonly EmailMessage Message = new("player@example.com", "Emne", "<p>html</p>", "tekst");

    [Fact]
    public async Task Posts_the_message_to_the_Brevo_API_with_the_key()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created);
        var transport = new BrevoEmailTransport(
            new HttpClient(handler) { BaseAddress = Options.Brevo.BaseAddress }, Microsoft.Extensions.Options.Options.Create(Options));

        await transport.SendAsync(Message, CancellationToken.None);

        Assert.Equal(HttpMethod.Post, handler.Request!.Method);
        Assert.Equal("https://api.brevo.com/v3/smtp/email", handler.Request.RequestUri!.ToString());
        Assert.Equal("test-api-key", handler.Request.Headers.GetValues("api-key").Single());

        using var body = JsonDocument.Parse(handler.Body!);
        var root = body.RootElement;
        Assert.Equal("risk@example.com", root.GetProperty("sender").GetProperty("email").GetString());
        Assert.Equal("player@example.com", root.GetProperty("to")[0].GetProperty("email").GetString());
        Assert.Equal("Emne", root.GetProperty("subject").GetString());
        Assert.Equal("<p>html</p>", root.GetProperty("htmlContent").GetString());
        Assert.Equal("tekst", root.GetProperty("textContent").GetString());
    }

    [Fact]
    public async Task An_error_from_Brevo_throws_so_the_dispatcher_retries()
    {
        var handler = new RecordingHandler(HttpStatusCode.Unauthorized, """{"code":"unauthorized"}""");
        var transport = new BrevoEmailTransport(
            new HttpClient(handler) { BaseAddress = Options.Brevo.BaseAddress }, Microsoft.Extensions.Options.Options.Create(Options));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => transport.SendAsync(Message, CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Contains("unauthorized", error.Message);
    }

    [Theory]
    [InlineData("", "risk@example.com", "https://risk.test", "key", "Provider")]
    [InlineData("Brevo", "", "https://risk.test", "key", "FromAddress")]
    [InlineData("Brevo", "risk@example.com", "/relative", "key", "PublicUrl")]
    [InlineData("Brevo", "risk@example.com", "https://risk.test", "", "ApiKey")]
    public void Invalid_configuration_is_reported(string provider, string from, string publicUrl, string apiKey, string expected)
    {
        var options = new EmailOptions
        {
            Provider = provider,
            FromAddress = from,
            PublicUrl = publicUrl,
            Brevo = { ApiKey = apiKey },
        };

        Assert.Contains(expected, options.Problem());
    }

    [Fact]
    public void Smtp_needs_no_api_key()
    {
        var options = new EmailOptions
        {
            Provider = EmailOptions.SmtpProvider,
            FromAddress = "risk@example.com",
            PublicUrl = "http://localhost:5173",
        };

        Assert.Null(options.Problem());
    }

    private sealed class RecordingHandler(HttpStatusCode status, string responseBody = "{}") : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(responseBody) };
        }
    }
}
