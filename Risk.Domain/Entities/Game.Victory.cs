using Risk.Domain.Exceptions;
using Risk.Domain.Map;

namespace Risk.Domain.Entities;

/// <summary>How the game is won: the whole board, or a completed mission.</summary>
public sealed partial class Game
{
    public void FinishWithWinner(Guid playerId)
    {
        EnsureState(GameState.InProgress, "A game can only be won while it is in progress.");
        var player = RequirePlayer(playerId);
        if (player.IsEliminated)
            throw new BusinessRuleException("PlayerEliminated", "An eliminated player cannot win the game.");

        WinnerId = player.Id;
        State = GameState.Finished;
        CurrentPlayerId = null;
        EndedAt = DateTimeOffset.UtcNow;
        BumpVersion();
        SummaryChanged();
    }

    /// <summary>Rejects a mission victory when the game is not running or plays without missions.</summary>
    public void EnsureMissionVictoryEnabled()
    {
        EnsureState(GameState.InProgress, "A mission can only be completed while the game is in progress.");
        if (Settings?.HasMissions != true)
            throw new BusinessRuleException("MissionsDisabled", "Mission victory is not enabled for this game.");
    }

    /// <summary>
    /// Completes the mission and ends the game with its player as the winner. The only way a game is
    /// won by a mission, whether the player claims it or a conquest completes it.
    /// </summary>
    public void WinByMission(MissionCard mission, MapGraph map)
    {
        EnsureMissionVictoryEnabled();
        if (mission.GameId != Id)
            throw new BusinessRuleException("MissionNotInGame", "The mission is not part of this game.");

        mission.Complete(this, map);
        FinishWithWinner(mission.PlayerId!.Value);
    }

    public bool ControlsAllTerritories(Guid playerId) =>
        _territories.Any() &&
        _territories.Where(territory => !territory.IsBlizzard)
            .All(territory => territory.OwnerId == playerId);
}
