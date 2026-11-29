using Risk.Application.Interfaces;

namespace Risk.Infrastructure.Email;

/// <summary>Delivers one mail to the provider. Only called by the background service that empties <see cref="EmailQueue"/>.</summary>
public interface IEmailTransport
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
