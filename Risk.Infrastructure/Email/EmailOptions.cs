namespace Risk.Infrastructure.Email;

/// <summary>
/// Sektionen "Email". I drift: Provider=Brevo og API-nøglen som secret-filen Email__Brevo__ApiKey.
/// Lokalt: Provider=Smtp mod Mailpit (se docker-compose.yml).
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";
    public const string BrevoProvider = "Brevo";
    public const string SmtpProvider = "Smtp";

    /// <summary><see cref="BrevoProvider"/> eller <see cref="SmtpProvider"/>.</summary>
    public string Provider { get; set; } = "";

    /// <summary>Afsenderen. Hos Brevo skal adressen være verificeret som afsender.</summary>
    public string FromAddress { get; set; } = "";

    public string FromName { get; set; } = "Risk";

    /// <summary>Frontendens adresse, som linkene i mailene peger på, fx https://risk.example eller http://localhost:5173.</summary>
    public string PublicUrl { get; set; } = "";

    /// <summary>Mindste tid mellem to mails af samme slags til samme adresse.</summary>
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

    /// <summary>Fejlbeskeden for den første ugyldige værdi, eller null. Kører ved opstart.</summary>
    public string? Problem()
    {
        if (Provider is not (BrevoProvider or SmtpProvider))
            return $"Email:Provider skal være '{BrevoProvider}' eller '{SmtpProvider}', men er '{Provider}'.";
        if (string.IsNullOrWhiteSpace(FromAddress))
            return "Email:FromAddress mangler.";
        if (!Uri.TryCreate(PublicUrl, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
            return "Email:PublicUrl skal være en absolut http(s)-adresse.";
        if (Provider == BrevoProvider && string.IsNullOrWhiteSpace(Brevo.ApiKey))
            return "Email:Brevo:ApiKey mangler.";
        return null;
    }
}
