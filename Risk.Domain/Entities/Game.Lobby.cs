using Risk.Domain.Exceptions;
using Risk.Domain.Map;
using Risk.Domain.Services;

namespace Risk.Domain.Entities;

/// <summary>Setting the game up: settings, players, and starting or ending it.</summary>
public sealed partial class Game
{
    public void ConfigureSettings(int maxPlayers, int turnTimeLimit, bool hasFogOfWar, bool hasMissions,
        int blizzardCount = 0, GameVictoryMode? victoryMode = null, CardTradeMode? cardTradeMode = null)
    {
        EnsureState(GameState.Lobby, "Settings can only be changed while the game is in the Lobby.");
        if (maxPlayers < _players.Count)
            throw new BusinessRuleException("MaxPlayers cannot be lower than the number of players already in the game.");

        if (Settings is null)
            Settings = new GameSetting(Id, maxPlayers, turnTimeLimit, hasFogOfWar, hasMissions,
                blizzardCount, victoryMode, cardTradeMode);
        else
            Settings.Update(maxPlayers, turnTimeLimit, hasFogOfWar, hasMissions,
                blizzardCount, victoryMode, cardTradeMode);

        BumpVersion();
        SummaryChanged();
    }

    public Player AddPlayer(Guid userId, string color)
    {
        EnsureState(GameState.Lobby, "The game has already started.");
        if (FindPlayerByUser(userId) is not null)
            throw new BusinessRuleException("You are already in this game.");
        if (_players.Any(p => p.Color == color.ToLowerInvariant()))
            throw new BusinessRuleException("A player has already picked this color.");
        if (_players.Count >= MaxPlayers)
            throw new BusinessRuleException("The game is full.");

        // Max + 1 instead of Count + 1, so a player leaving never causes duplicate turn orders.
        var turnOrder = _players.Count == 0 ? 1 : _players.Max(p => p.TurnOrder) + 1;
        var player = new Player(Id, userId, color, turnOrder);
        _players.Add(player);
        BumpVersion();
        SummaryChanged();
        return player;
    }

    public void RemovePlayer(Guid playerId)
    {
        EnsureState(GameState.Lobby, "Cannot leave a game that has already started.");
        _players.Remove(RequirePlayer(playerId));
        BumpVersion();
        SummaryChanged();
    }

    /// <summary>
    /// Starts the game, lays out the board and distributes playable territories between
    /// the players, with <see cref="GameSetting.BlizzardCount"/> of them turned into blizzards.
    /// </summary>
    /// <param name="map">The board.</param>
    /// <param name="random">
    /// Decides the turn order, blizzard placement, territory ownership and initial troop placement.
    /// </param>
    public void Start(MapGraph map, Random random)
    {
        EnsureState(GameState.Lobby, "Game can only be started from the Lobby state.");
        if (map.TerritoryIds.Count == 0)
            throw new DomainValidationException("The map has no territories.");
        if (_players.Count is < GameSetting.MinPlayers or > GameSetting.DefaultMaxPlayers)
            throw new BusinessRuleException(
                $"A classic Risk game requires between {GameSetting.MinPlayers} and {GameSetting.DefaultMaxPlayers} players.");

        // The turn order is drawn at random and stays fixed for the rest of the game.
        var seats = TurnRules.RandomSeats(_players.Count, random);
        for (var index = 0; index < _players.Count; index++)
            _players[index].AssignTurnOrder(seats[index]);

        _territories.AddRange(BoardSetup.CreateTerritories(
            Id, map, Settings?.BlizzardCount ?? 0, minPlayable: _players.Count, random));
        var players = _players.OrderBy(player => player.TurnOrder).ToList();
        BoardSetup.Deal(_territories, players, random);

        // The first player's turn starts like any other, with reinforcements to deploy.
        var firstPlayer = players.First();
        Round = 1;
        firstPlayer.AddReinforcements(ReinforcementsAtTurnStart(firstPlayer, map));
        CurrentPlayerId = firstPlayer.Id;
        CurrentPhase = GamePhase.Deployment;
        State = GameState.InProgress;
        StartedAt = DateTimeOffset.UtcNow;
        TurnStartedAt = StartedAt;
        BumpVersion();
        SummaryChanged();
    }

    public void End()
    {
        EnsureState(GameState.InProgress, "Game can only be ended when in progress.");
        State = GameState.Finished;
        EndedAt = DateTimeOffset.UtcNow;
        BumpVersion();
        SummaryChanged();
    }
}
