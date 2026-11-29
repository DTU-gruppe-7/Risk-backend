using Risk.Application.Interfaces;
using Risk.Domain.Entities;
using Risk.Domain.Events;

namespace Risk.Application.Realtime;

/// <summary>What the saved events mean for the realtime clients: which games and lobby entries to push.</summary>
/// <param name="GameIds">Games whose watchers get a new state.</param>
/// <param name="LobbyGameIds">Games whose entry in the game list changed.</param>
/// <param name="CardHandovers">Cards that ended up with a new holder, one per card.</param>
public sealed record RealtimeChanges(
    IReadOnlyCollection<Guid> GameIds,
    IReadOnlyCollection<Guid> LobbyGameIds,
    IReadOnlyList<CardHandover> CardHandovers)
{
    public static RealtimeChanges From(IEnumerable<IDomainEvent> events)
    {
        var gameIds = new List<Guid>();
        var lobbyGameIds = new List<Guid>();
        // The holder before the first handover, per card: a card passed on twice in one change is announced once.
        var previousHolders = new Dictionary<BonusCard, Guid?>();

        foreach (var domainEvent in events)
        {
            switch (domainEvent)
            {
                case GameChanged changed:
                    gameIds.Add(changed.GameId);
                    break;
                case GameSummaryChanged summary:
                    lobbyGameIds.Add(summary.GameId);
                    break;
                case BonusCardHandedOver handover:
                    gameIds.Add(handover.Card.GameId);
                    previousHolders.TryAdd(handover.Card, handover.PreviousPlayerId);
                    break;
            }
        }

        var handovers = previousHolders
            .Where(entry => entry.Key.PlayerId is { } holder && holder != entry.Value)
            .Select(entry => new CardHandover(entry.Key, entry.Value))
            .ToList();
        return new RealtimeChanges(gameIds.Distinct().ToList(), lobbyGameIds.Distinct().ToList(), handovers);
    }
}

/// <summary>Pushes saved changes to the game and lobby hubs.</summary>
public sealed class RealtimeEventDispatcher(
    GameUpdatePublisher gamePublisher,
    LobbyUpdatePublisher lobbyPublisher) : IDomainEventDispatcher
{
    /// <summary>
    /// The games and the lobby are pushed independently, so a failure in one does not hold back the other.
    /// Failures are thrown together afterwards, for the caller to log.
    /// </summary>
    public async Task DispatchAsync(IReadOnlyList<IDomainEvent> events, CancellationToken cancellationToken = default)
    {
        var changes = RealtimeChanges.From(events);
        var failures = new List<Exception>();

        if (changes.GameIds.Count > 0)
            await CollectFailureAsync(
                () => gamePublisher.PublishAsync(changes.GameIds, changes.CardHandovers, cancellationToken), failures);
        if (changes.LobbyGameIds.Count > 0)
            await CollectFailureAsync(
                () => lobbyPublisher.PublishAsync(changes.LobbyGameIds, cancellationToken), failures);

        if (failures.Count > 0)
            throw new AggregateException("Failed to push saved changes to realtime clients.", failures);
    }

    private static async Task CollectFailureAsync(Func<Task> push, List<Exception> failures)
    {
        try
        {
            await push();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            failures.Add(exception);
        }
    }
}
