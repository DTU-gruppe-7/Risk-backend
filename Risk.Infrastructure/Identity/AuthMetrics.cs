using System.Diagnostics.Metrics;

namespace Risk.Infrastructure.Identity;

/// <summary>
/// Counts login attempts by result, so failed attempts can be seen in Grafana and raise an alert (OWASP A09).
/// The counters only have the result as a tag, never the email or user id.
/// </summary>
public sealed class AuthMetrics
{
    public const string MeterName = "Risk.Auth";

    private readonly Counter<long> _loginAttempts;

    public AuthMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _loginAttempts = meter.CreateCounter<long>(
            "risk.auth.login.attempts", unit: "{attempt}", description: "Loginforsøg fordelt på resultat.");
    }

    public void LoginAttempt(string result) =>
        _loginAttempts.Add(1, new KeyValuePair<string, object?>("result", result));
}