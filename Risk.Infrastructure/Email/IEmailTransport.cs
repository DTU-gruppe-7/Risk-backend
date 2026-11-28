using Risk.Application.Interfaces;

namespace Risk.Infrastructure.Email;

/// <summary>Leverer én mail til udbyderen. Kaldes kun af baggrundsservicen, der tømmer <see cref="EmailQueue"/>.</summary>
public interface IEmailTransport
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
