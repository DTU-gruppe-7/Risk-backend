using Risk.Domain.Common;
using Risk.Domain.Events;
using Risk.Domain.Exceptions;
using Risk.Domain.Map;

namespace Risk.Domain.Entities;

/// <summary>
/// Represents an active or completed Risk game session.
/// Acts as the aggregate root for a single game: settings and players are
/// only changed through this class, so the game rules live in one place.
/// <para>
/// The class is split by area into partial files (Game.Lobby.cs, Game.Turns.cs, ...). This file
/// holds the state and the lookups every area shares.
/// </para>
/// </summary>
public sealed partial class Game : AggregateRoot
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();

    /// <summary>
    /// Increases on every change to the aggregate. Used as a concurrency token,
    /// and lets clients ignore pushed updates older than what they already have.
    /// </summary>
    public long Version { get; private set; }

    /// <summary>The user who created and hosts the game.</summary>
    public Guid HostId { get; private set; }

    public GameState State { get; private set; } = GameState.Lobby;

    public Guid? WinnerId { get; private set; }

    /// <summary>The player whose turn it currently is.</summary>
    public Guid? CurrentPlayerId { get; private set; }

    public GamePhase CurrentPhase { get; private set; } = GamePhase.Deployment;

    /// <summary>
    /// The current round, starting at 1 when the game starts. A new round begins when the turn
    /// passes back to the first active player in turn order. 0 while in the Lobby.
    /// </summary>
    public int Round { get; private set; }

    /// <summary>
    /// A secret mission can only win the game once every player has had a turn, so the starting
    /// player cannot win on their first turn just by completing a continent they almost own.
    /// </summary>
    public bool IsMissionVictoryAllowed => Round > 1;

    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? TurnStartedAt { get; private set; }
    /// <summary>When the game was won, also while it is still <see cref="GameState.Concluding"/>.</summary>
    public DateTimeOffset? EndedAt { get; private set; }
    public bool HasConqueredTerritoryThisTurn { get; private set; }

    /// <summary>The territory bonus for traded cards is given at most once per turn (official rule).</summary>
    public bool HasReceivedTerritoryBonusThisTurn { get; private set; }
    /// <summary>Sets traded by all players so far, in both trade modes. Progressive set values are based on it.</summary>
    public int BonusCardTradeCount { get; private set; }
    public Guid? PendingConquestFromTerritoryId { get; private set; }
    public Guid? PendingConquestToTerritoryId { get; private set; }

    // Navigation properties
    public GameSetting? Settings { get; private set; }
    private readonly List<Player> _players = [];
    public IReadOnlyCollection<Player> Players => _players.AsReadOnly();

    /// <summary>This game's state for each map territory. Empty until the game starts.</summary>
    private readonly List<Territory> _territories = [];
    public IReadOnlyCollection<Territory> Territories => _territories.AsReadOnly();

    // EF Core requires a parameterless constructor
    private Game() { }

    public Game(Guid hostId)
    {
        HostId = Guard.NotEmpty(hostId, nameof(hostId));
        Settings = new GameSetting(Id);
        Raise(new GameChanged(Id));
        Raise(new GameSummaryChanged(Id));
    }

    public int MaxPlayers => Settings?.MaxPlayers ?? GameSetting.DefaultMaxPlayers;

    public bool IsHost(Guid userId) => HostId == userId;

    /// <summary>True for the host and for every user who has joined as a player.</summary>
    public bool HasParticipant(Guid userId) =>
        IsHost(userId) || FindPlayerByUser(userId) is not null;

    /// <summary>The user ids of every player and the host, each once (a host who plays is not repeated).</summary>
    public IEnumerable<Guid> ParticipantUserIds =>
        _players.Select(p => p.UserId).Append(HostId).Distinct();

    public Player? FindPlayer(Guid playerId) => _players.FirstOrDefault(p => p.Id == playerId);

    /// <summary>The player the given user plays as, or null when the user is not a player (e.g. a host who only watches).</summary>
    public Player? FindPlayerByUser(Guid userId) => _players.FirstOrDefault(p => p.UserId == userId);

    /// <summary>This game's state for the territory with the given state id, or null when it is not part of the game.</summary>
    public Territory? FindTerritory(Guid territoryId) => _territories.FirstOrDefault(t => t.Id == territoryId);

    /// <summary>Rejects an action from a player whose turn it is not.</summary>
    public void EnsureCurrentTurn(Guid playerId)
    {
        if (CurrentPlayerId != playerId)
            throw new BusinessRuleException("NotYourTurn", "It is not this player's turn.");
    }

    /// <summary>The board with this game's territory state. Requires <see cref="Territories"/> to be loaded.</summary>
    public GameBoard BoardOn(MapGraph map) => new(map, _territories);

    private Player RequirePlayer(Guid playerId) =>
        FindPlayer(playerId) ?? throw new BusinessRuleException("PlayerNotInGame", "The player is not part of this game.");

    /// <summary>Rejects an action the game's state does not allow. The code follows from the state that was expected.</summary>
    private void EnsureState(GameState expected, string message)
    {
        if (State == expected)
            return;

        var code = expected switch
        {
            GameState.InProgress => "GameNotInProgress",
            GameState.Lobby => "GameAlreadyStarted",
            _ => "InvalidGameState",
        };
        throw new BusinessRuleException(code, message);
    }

    /// <summary>Every change to the aggregate goes through here, so every change raises <see cref="GameChanged"/>.</summary>
    private void BumpVersion()
    {
        Version++;
        Raise(new GameChanged(Id));
    }

    /// <summary>For changes the game list shows, see <see cref="GameSummaryChanged"/>.</summary>
    private void SummaryChanged() => Raise(new GameSummaryChanged(Id));
}

/// <summary>A conquered territory waiting for the attacker to move troops in, and how many they may move.</summary>
/// <param name="From">The territory that attacked.</param>
/// <param name="To">The conquered territory.</param>
public sealed record PendingConquest(Territory From, Territory To, int MinTroops, int MaxTroops);

public enum GameState
{
    Lobby,
    InProgress,
    /// <summary>
    /// The game has a winner and nothing more can be played, but it is not finished until every
    /// player still in the game has seen the result (<see cref="Game.AcknowledgeResult"/>), or
    /// <see cref="Game.ConclusionTimeout"/> has passed.
    /// </summary>
    Concluding,
    Finished
}

public enum GamePhase
{
    Deployment,
    Attack,
    Fortify
}
