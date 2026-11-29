using Risk.Domain.Exceptions;
using Risk.Domain.Map;
using Risk.Domain.Services;

namespace Risk.Domain.Entities;

/// <summary>The turn cycle: deploying, ending phases, fortifying and timed-out turns.</summary>
public sealed partial class Game
{
    public void EndPhase(Guid playerId, GamePhase expectedNextPhase, MapGraph map, DateTimeOffset now)
    {
        EnsureState(GameState.InProgress, "A phase can only be ended while the game is in progress.");
        EnsureCurrentTurn(playerId);
        if (RequirePlayer(playerId).IsEliminated)
            throw new BusinessRuleException("PlayerEliminated", "An eliminated player cannot end a phase.");
        EnsureNoPendingConquest();
        if (expectedNextPhase != TurnRules.NextPhase(CurrentPhase))
            throw new BusinessRuleException("WrongNextPhase", $"The next phase must be {TurnRules.NextPhase(CurrentPhase)}.");
        if (expectedNextPhase == GamePhase.Attack && RequirePlayer(playerId).ReinforcementTroops > 0)
            throw new BusinessRuleException("TroopsLeftToDeploy", "All reinforcement troops must be deployed before attacking.");

        if (expectedNextPhase == GamePhase.Attack)
        {
            CurrentPhase = GamePhase.Attack;
        }
        else if (expectedNextPhase == GamePhase.Fortify)
        {
            CurrentPhase = GamePhase.Fortify;
        }
        else
        {
            AdvanceTurn(map, now);
            return;
        }

        BumpVersion();
    }

    /// <summary>True when the game is running, has a turn time limit and the current turn has used it up.</summary>
    public bool IsTurnTimedOut(DateTimeOffset now)
    {
        var limit = Settings?.TurnTimeLimit ?? 0;
        return State == GameState.InProgress &&
               limit > 0 &&
               TurnStartedAt is not null &&
               TurnStartedAt.Value.AddSeconds(limit) <= now;
    }

    /// <summary>
    /// Ends a timed-out turn. A pending conquest must be completed first
    /// (<see cref="CompletePendingConquestWithMinimumTroops"/>), so no territory is left with 0 troops.
    /// Troops the player did not deploy are placed at random on their territories, so they are
    /// neither lost nor saved up for a later turn.
    /// </summary>
    /// <param name="random">Decides where undeployed troops are placed.</param>
    public bool AdvanceIfTurnTimedOut(MapGraph map, DateTimeOffset now, Random random)
    {
        EnsureState(GameState.InProgress, "A turn can only time out while the game is in progress.");
        if (!IsTurnTimedOut(now))
            return false;

        EnsureNoPendingConquest();
        DeployRemainingReserveRandomly(random);
        AdvanceTurn(map, now);
        return true;
    }

    private void DeployRemainingReserveRandomly(Random random)
    {
        if (CurrentPlayerId is not { } playerId)
            return;

        var player = RequirePlayer(playerId);
        var troops = player.ReinforcementTroops;
        if (troops == 0)
            return;

        var owned = _territories.Where(territory => territory.OwnerId == playerId).ToList();
        if (owned.Count == 0)
            return;

        player.PlaceTroops(troops);
        BoardSetup.PlaceRandomly(owned, troops, random);
    }

    private void AdvanceTurn(MapGraph map, DateTimeOffset now)
    {
        var (next, startsNewRound) = TurnRules.NextPlayer(_players, CurrentPlayerId);
        if (startsNewRound)
            Round++;

        next.AddReinforcements(ReinforcementsAtTurnStart(next, map));
        HasConqueredTerritoryThisTurn = false;
        HasReceivedTerritoryBonusThisTurn = false;
        CurrentPlayerId = next.Id;
        CurrentPhase = GamePhase.Deployment;
        TurnStartedAt = now;
        BumpVersion();
    }

    /// <summary>
    /// Troops a player gets when their turn starts, including the first-round bonus
    /// (<see cref="ReinforcementRules.FirstRoundBonus"/>).
    /// </summary>
    private int ReinforcementsAtTurnStart(Player player, MapGraph map)
    {
        var troops = ReinforcementRules.ForTerritories(
            _territories.Count(t => t.OwnerId == player.Id),
            BoardOn(map).ContinentBonusFor(player.Id));
        return Round == 1 ? troops + ReinforcementRules.FirstRoundBonus(player.TurnOrder) : troops;
    }

    public void Fortify(Guid playerId, Territory from, Territory to, int troops, MapGraph map, DateTimeOffset now)
    {
        EnsureState(GameState.InProgress, "Fortification can only happen while the game is in progress.");
        if (CurrentPhase != GamePhase.Fortify)
            throw new BusinessRuleException("NotInFortifyPhase", "Fortification can only happen during the Fortify phase.");
        EnsureCurrentTurn(playerId);
        if (RequirePlayer(playerId).IsEliminated)
            throw new BusinessRuleException("PlayerEliminated", "An eliminated player cannot fortify.");
        if (from.GameId != Id || to.GameId != Id)
            throw new BusinessRuleException("TerritoryNotInGame", "Both territories must belong to this game.");
        EnsureNoPendingConquest();
        if (troops <= 0)
            throw new BusinessRuleException("NoTroopsMoved", "At least one troop must be moved.");

        var board = BoardOn(map);
        if (!board.CanFortify(from.Identifier, to.Identifier, playerId))
            throw new BusinessRuleException("InvalidFortify", "The selected territories cannot be fortified.");
        if (troops >= from.TroopCount)
            throw new BusinessRuleException("MustKeepOneTroop", "The originating territory must retain at least one troop.");

        from.RemoveTroops(troops);
        to.AddTroops(troops);
        AdvanceTurn(map, now);
    }

    public void DeployTroops(Guid playerId, Territory territory, int troops)
    {
        EnsureState(GameState.InProgress, "Troops can only be deployed while the game is in progress.");
        if (CurrentPhase != GamePhase.Deployment)
            throw new BusinessRuleException("NotInDeploymentPhase", "Troops can only be deployed during the Deployment phase.");
        EnsureCurrentTurn(playerId);
        EnsureNoPendingConquest();

        var player = RequirePlayer(playerId);
        if (territory.GameId != Id)
            throw new BusinessRuleException("TerritoryNotInGame", "The territory is not part of this game.");
        if (territory.OwnerId != playerId)
            throw new BusinessRuleException("DeployOnlyOwnTerritory", "You can only deploy troops to your own territories.");

        player.PlaceTroops(troops);
        territory.AddTroops(troops);
        if (player.ReinforcementTroops == 0)
            CurrentPhase = GamePhase.Attack;
        BumpVersion();
    }
}
