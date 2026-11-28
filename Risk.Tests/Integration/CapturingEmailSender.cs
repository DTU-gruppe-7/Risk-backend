using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Risk.Application.Interfaces;

namespace Risk.Tests.Integration;

/// <summary>Replaces the email queue in the integration tests, so a test can open the link a user would get.</summary>
public sealed partial class CapturingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    public void Send(EmailMessage message) => _sent.Enqueue(message);

    public IReadOnlyList<EmailMessage> SentTo(string email) =>
        _sent.Where(m => m.To.Equals(email, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>userId and token from the newest link to <paramref name="page"/> sent to the address.</summary>
    public (string UserId, string Token) LatestLink(string email, string page)
    {
        var message = SentTo(email).LastOrDefault(m => m.TextBody.Contains($"/{page}?"))
            ?? throw new InvalidOperationException($"No {page} email was sent to {email}.");
        var match = LinkPattern().Match(message.TextBody);
        return (Uri.UnescapeDataString(match.Groups["id"].Value), Uri.UnescapeDataString(match.Groups["token"].Value));
    }

    [GeneratedRegex(@"\?userId=(?<id>[^&\s]+)&token=(?<token>\S+)")]
    private static partial Regex LinkPattern();
}
