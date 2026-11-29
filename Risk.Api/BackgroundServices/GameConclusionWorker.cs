using Risk.Application.Games;

namespace Risk.Api.BackgroundServices;

/// <summary>
/// Runs <see cref="GameConclusionService"/> on a timer. The timeout is a day long, so once a minute is
/// plenty, and the database is not asked every second as for turn timeouts.
/// </summary>
public sealed class GameConclusionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<GameConclusionWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var conclusions = scope.ServiceProvider.GetRequiredService<GameConclusionService>();
                await conclusions.FinishExpiredAsync(DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Failed to finish won games that have waited too long.");
            }
        }
    }
}
