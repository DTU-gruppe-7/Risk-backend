namespace Risk.Application.Interfaces;

/// <summary>An email ready to send. Both bodies are sent, so clients without HTML still get the link.</summary>
public sealed record EmailMessage(string To, string Subject, string HtmlBody, string TextBody);

/// <summary>
/// Sends email. The implementation only queues the message and returns at once, so a slow or
/// failing mail provider never blocks or fails the request, and the response time does not
/// reveal whether a mail was sent.
/// </summary>
public interface IEmailSender
{
    void Send(EmailMessage message);
}
