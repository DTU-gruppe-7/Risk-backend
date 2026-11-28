using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Risk.Application.Interfaces;

namespace Risk.Infrastructure.Email;

/// <summary>
/// <see cref="IEmailSender"/> lægger kun mailen i en kø i hukommelsen. En baggrundsservice i API'et
/// tømmer den. Derfor venter et request aldrig på Brevo, og svartiden afslører ikke, om der blev sendt
/// en mail. En mail i køen går tabt, hvis API'et genstarter. Brugeren kan bede om en ny.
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
