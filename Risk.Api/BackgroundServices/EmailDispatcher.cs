using Risk.Infrastructure.Email;

namespace Risk.Api.BackgroundServices;

/// <summary>
/// Empties the <see cref="EmailQueue"/> and hands the mails to the provider. If a mail fails, it is
/// retried a few times. The log never mentions the recipient's address.
/// </summary>
public sealed class EmailDispatcher(
    EmailQueue queue,
    IEmailTransport transport,
    ILogger<EmailDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10)];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var message in queue.Reader.ReadAllAsync(stoppingToken))
            {
                for (var attempt = 0; ; attempt++)
                {
                    try
                    {
                        await transport.SendAsync(message, stoppingToken);
                        logger.LogInformation("Sent the email '{Subject}'.", message.Subject);
                        break;
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        if (attempt >= RetryDelays.Length)
                        {
                            logger.LogError(exception, "Gave up sending the email '{Subject}' after {Attempts} attempts.",
                                message.Subject, attempt + 1);
                            break;
                        }
                        logger.LogWarning(exception, "Sending the email '{Subject}' failed. Retrying.", message.Subject);
                        await Task.Delay(RetryDelays[attempt], stoppingToken);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }
}
