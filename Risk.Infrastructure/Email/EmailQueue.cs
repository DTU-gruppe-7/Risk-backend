using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Risk.Application.Interfaces;

namespace Risk.Infrastructure.Email;

/// <summary>
/// <see cref="IEmailSender"/> only puts the mail in an in-memory queue. A background service in the API
/// empties it. So a request never waits for Brevo, and the response time does not reveal whether a mail
/// was sent. A mail in the queue is lost if the API restarts. The user can ask for a new one.
/// </summary>
public sealed class EmailQueue(ILogger<EmailQueue> logger) : IEmailSender
{
    private const int Capacity = 500;

    private readonly Channel<EmailMessage> _channel = Channel.CreateBounded<EmailMessage>(
        new BoundedChannelOptions(Capacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

    public ChannelReader<EmailMessage> Reader => _channel.Reader;

    public void Send(EmailMessage message)
    {
        if (!_channel.Writer.TryWrite(message))
            logger.LogWarning("The email queue is full ({Capacity}). The email '{Subject}' was dropped.",
                Capacity, message.Subject);
    }
}
