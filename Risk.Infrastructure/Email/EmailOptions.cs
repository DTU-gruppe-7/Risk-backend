namespace Risk.Infrastructure.Email;

/// <summary>
/// The "Email" section. In production: Provider=Brevo and the API key as the secret file Email__Brevo__ApiKey.
/// Locally: Provider=Smtp against Mailpit (see docker-compose.yml).
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";
    public const string BrevoProvider = "Brevo";
    public const string SmtpProvider = "Smtp";

    /// <summary><see cref="BrevoProvider"/> or <see cref="SmtpProvider"/>.</summary>
    public string Provider { get; set; } = "";

    /// <summary>The sender. At Brevo the address must be verified as a sender.</summary>
    public string FromAddress { get; set; } = "";

    public string FromName { get; set; } = "Risk";

    /// <summary>The frontend's address, which the links in the mails point to, e.g. https://risk.example or http://localhost:5173.</summary>
    public string PublicUrl { get; set; } = "";

    /// <summary>The shortest time between two mails of the same kind to the same address.</summary>
    public int CooldownSeconds { get; set; } = 60;

    public BrevoOptions Brevo { get; set; } = new();
    public SmtpOptions Smtp { get; set; } = new();

    public sealed class BrevoOptions
    {
        public string ApiKey { get; set; } = "";
        public Uri BaseAddress { get; set; } = new("https://api.brevo.com/");
    }

    public sealed class SmtpOptions
    {
        public string Host { get; set; } = "localhost";
        public int Port { get; set; } = 1025;
    }

    /// <summary>The error message for the first invalid value, or null. Runs at startup.</summary>
    public string? Problem()
    {
        if (Provider is not (BrevoProvider or SmtpProvider))
            return $"Email:Provider must be '{BrevoProvider}' or '{SmtpProvider}', but is '{Provider}'.";
        if (string.IsNullOrWhiteSpace(FromAddress))
            return "Email:FromAddress is missing.";
        if (!Uri.TryCreate(PublicUrl, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
            return "Email:PublicUrl must be an absolute http(s) address.";
        if (Provider == BrevoProvider && string.IsNullOrWhiteSpace(Brevo.ApiKey))
            return "Email:Brevo:ApiKey is missing.";
        return null;
    }
}
