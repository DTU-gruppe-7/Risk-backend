using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Risk.Application.Exceptions;
using Risk.Application.Games;
using Risk.Application.Interfaces;
using Risk.Domain.Entities;

namespace Risk.Infrastructure.Persistence;

/// <summary>
/// Commits changes and then tells the clients watching a game about it. Changed games are read from
/// the change tracker, so every use case (and the turn timeout worker) pushes updates without
/// having to remember to. Bonus cards that got a new owner are read the same way, so the player who
/// got them is told (<see cref="CardHandover"/>). Changes the lobby shows (players, settings, state)
/// are also sent to the lobby (<see cref="LobbyUpdatePublisher"/>).
/// </summary>
public sealed class UnitOfWork(
    AppDbContext context,
    GameUpdatePublisher publisher,
    LobbyUpdatePublisher lobbyPublisher,
    ILogger<UnitOfWork> logger) : IUnitOfWork
{
    private readonly HashSet<Guid> _changedGameIds = [];
    private readonly HashSet<Guid> _lobbyChangedGameIds = [];
    private readonly List<CardHandover> _cardHandovers = [];
    private bool _inTransaction;

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // Must be read before saving: afterwards every entry is Unchanged.
        var changed = ChangedGameIds();
        var handovers = CardHandovers();
        var lobbyChanged = LobbyChangedGameIds();
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // Translated here, so Application and the API never depend on EF Core types.
            throw new ConcurrencyConflictException(ex);
        }

        _changedGameIds.UnionWith(changed);
        _cardHandovers.AddRange(handovers);
        _lobbyChangedGameIds.UnionWith(lobbyChanged);
        // Inside a transaction nothing is final until it commits.
        if (!_inTransaction)
            await PublishAsync(cancellationToken);
    }

    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        _inTransaction = true;
        return new Transaction(this, transaction);
    }

    private List<Guid> ChangedGameIds() =>
        context.ChangeTracker.Entries()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(entry => entry.Entity switch
            {
                Game game => game.Id,
                Player player => player.GameId,
                Territory territory => territory.GameId,
                GameSetting settings => settings.GameId,
                BonusCard card => card.GameId,
                MissionCard card => card.GameId,
                _ => Guid.Empty,
            })
            .Where(id => id != Guid.Empty)
            .ToList();

    /// <summary>
    /// Games whose lobby summary changes: created or deleted, a player joined or left, new settings,
    /// or a new state or host. Moves in a running game change none of these, so they never reach the lobby.
    /// </summary>
    private List<Guid> LobbyChangedGameIds() =>
        context.ChangeTracker.Entries()
            .Select(entry => (entry.State, entry.Entity) switch
            {
                (EntityState.Added or EntityState.Deleted, Game game) => game.Id,
                (EntityState.Modified, Game game)
                    when entry.Property(nameof(Game.State)).IsModified || entry.Property(nameof(Game.HostId)).IsModified
                    => game.Id,
                (EntityState.Added or EntityState.Deleted, Player player) => player.GameId,
                (EntityState.Added or EntityState.Modified, GameSetting settings) => settings.GameId,
                _ => Guid.Empty,
            })
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

    /// <summary>Bonus cards about to get a new owner, with who held them before (null: the draw pile).</summary>
    private List<CardHandover> CardHandovers() =>
        context.ChangeTracker.Entries<BonusCard>()
            .Where(entry => entry.State == EntityState.Modified && entry.Property(card => card.PlayerId).IsModified)
            .Select(entry => new CardHandover(entry.Entity, entry.Property(card => card.PlayerId).OriginalValue))
            .Where(handover => handover.Card.PlayerId is not null && handover.Card.PlayerId != handover.PreviousPlayerId)
            .ToList();

    private async Task PublishAsync(CancellationToken cancellationToken)
    {
        await PublishGamesAsync(cancellationToken);
        await PublishLobbyAsync(cancellationToken);
    }

    private async Task PublishGamesAsync(CancellationToken cancellationToken)
    {
        if (_changedGameIds.Count == 0)
            return;

        var gameIds = _changedGameIds.ToList();
        var handovers = _cardHandovers.ToList();
        _changedGameIds.Clear();
        _cardHandovers.Clear();
        try
        {
            await publisher.PublishAsync(gameIds, handovers, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The change is already saved. A missed push must not turn into a failed request:
            // clients still get the state on their next fetch or rejoin.
            logger.LogError(exception, "Failed to push updates for games {GameIds}.", gameIds);
        }
    }

    private async Task PublishLobbyAsync(CancellationToken cancellationToken)
    {
        if (_lobbyChangedGameIds.Count == 0)
            return;

        var gameIds = _lobbyChangedGameIds.ToList();
        _lobbyChangedGameIds.Clear();
        try
        {
            await lobbyPublisher.PublishAsync(gameIds, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Same as for games: the lobby still gets the list on its next fetch.
            logger.LogError(exception, "Failed to push lobby updates for games {GameIds}.", gameIds);
        }
    }

    private sealed class Transaction(UnitOfWork owner, IDbContextTransaction inner) : IUnitOfWorkTransaction
    {
        public async Task CommitAsync(CancellationToken cancellationToken = default)
        {
            await inner.CommitAsync(cancellationToken);
            owner._inTransaction = false;
            await owner.PublishAsync(cancellationToken);
        }

        // Disposing an uncommitted EF transaction rolls it back, so nothing is pushed.
        public async ValueTask DisposeAsync()
        {
            if (owner._inTransaction)
            {
                owner._inTransaction = false;
                owner._changedGameIds.Clear();
                owner._cardHandovers.Clear();
                owner._lobbyChangedGameIds.Clear();
            }
            await inner.DisposeAsync();
        }
    }
}
