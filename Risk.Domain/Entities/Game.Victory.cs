using Risk.Domain.Exceptions;
using Risk.Domain.Map;

namespace Risk.Domain.Entities;

/// <summary>
/// How the game is won (the whole board, or a completed mission), and how it is finished afterwards:
/// once a player has won, every player still in the game is shown the result, and the game only
/// counts as finished when they have all seen it, or <see cref="ConclusionTimeout"/> has passed.
/// </summary>
public sealed partial class Game
{
    /// <summary>A won game is finished this long after it was won, even if not every player has seen the result.</summary>
    public static readonly TimeSpan ConclusionTimeout = TimeSpan.FromHours(24);

    /// <summary>
    /// Ends the play with the player as the winner. The game is then <see cref="GameState.Concluding"/>:
    /// nothing more can be played, but it is only finished once the players have seen the result.
    /// </summary>
    public void DeclareWinner(Guid playerId)
    {
        EnsureState(GameState.InProgress, "A game can only be won while it is in progress.");
        var player = RequirePlayer(playerId);
        if (player.IsEliminated)
            throw new BusinessRuleException("PlayerEliminated", "An eliminated player cannot win the game.");

        WinnerId = player.Id;
        State = GameState.Concluding;
        CurrentPlayerId = null;
        EndedAt = DateTimeOffset.UtcNow;
        BumpVersion();
        SummaryChanged();
    }

    /// <summary>
    /// Notes that the player has seen the result. When every player still in the game has, the game
    /// is finished. Eliminated players may also see it, but the game does not wait for them.
    /// Seeing it again, or after the game is finished, changes nothing.
    /// </summary>
    public void AcknowledgeResult(Guid playerId)
    {
        var player = RequirePlayer(playerId);
        if (State == GameState.Finished || player.HasSeenResult)
            return;
        EnsureState(GameState.Concluding, "The result can only be seen once the game has been won.");

        player.MarkResultSeen();
        if (_players.Where(p => !p.IsEliminated).All(p => p.HasSeenResult))
            Finish();
        else
            BumpVersion();
    }

    /// <summary>Finishes a won game when <see cref="ConclusionTimeout"/> has passed. Returns whether it did.</summary>
    public bool FinishIfConclusionExpired(DateTimeOffset now)
    {
        if (State != GameState.Concluding || EndedAt is null || EndedAt.Value + ConclusionTimeout > now)
            return false;

        Finish();
        return true;
    }

    private void Finish()
    {
        State = GameState.Finished;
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
        DeclareWinner(mission.PlayerId!.Value);
    }

    public bool ControlsAllTerritories(Guid playerId) =>
        _territories.Any() &&
        _territories.Where(territory => !territory.IsBlizzard)
            .All(territory => territory.OwnerId == playerId);
}
