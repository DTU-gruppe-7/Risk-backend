using Risk.Domain.Exceptions;
using Risk.Domain.Services;

namespace Risk.Domain.Entities;

/// <summary>Battles and conquests: troop losses, the pending conquest and eliminating defeated players.</summary>
public sealed partial class Game
{
    public void RecordConquest(Guid playerId)
    {
        EnsureState(GameState.InProgress, "A territory can only be conquered while the game is in progress.");
        if (CurrentPhase != GamePhase.Attack || CurrentPlayerId != playerId)
            throw new BusinessRuleException("NotInAttackPhase", "A territory can only be conquered during the active player's Attack phase.");
        if (HasConqueredTerritoryThisTurn)
            return;

        HasConqueredTerritoryThisTurn = true;
        BumpVersion();
    }

    /// <summary>True while a conquered territory still waits for the attacker to choose how many troops to move in.</summary>
    public bool HasPendingConquest =>
        PendingConquestFromTerritoryId is not null || PendingConquestToTerritoryId is not null;

    /// <summary>
    /// The conquest waiting for troops to move in, with the limits <see cref="CompletePendingConquest"/>
    /// accepts. Null when nothing is pending. Requires <see cref="Territories"/> to be loaded.
    /// </summary>
    public PendingConquest? FindPendingConquest()
    {
        var from = _territories.FirstOrDefault(t => t.Id == PendingConquestFromTerritoryId);
        var to = _territories.FirstOrDefault(t => t.Id == PendingConquestToTerritoryId);
        if (from is null || to is null)
            return null;

        var (minTroops, maxTroops) = ConquestTroopLimits(from);
        return new PendingConquest(from, to, minTroops, maxTroops);
    }

    /// <summary>The troops that may move into a conquered territory: at least one, and the origin keeps at least one.</summary>
    private static (int Min, int Max) ConquestTroopLimits(Territory from) => (1, from.TroopCount - 1);

    /// <summary>Blocks every action that must not happen before a pending conquest is completed.</summary>
    public void EnsureNoPendingConquest()
    {
        if (HasPendingConquest)
            throw new BusinessRuleException("PendingConquest", "A pending conquest must be completed first.");
    }

    /// <summary>
    /// Completes a pending conquest with the minimum of one troop, so a turn never ends with a
    /// territory holding 0 troops. Returns who attacked and who lost the territory, so the caller
    /// can apply the rest of the conquest (elimination, cards, victory). Null if nothing was pending.
    /// </summary>
    public (Guid AttackerId, Guid DefeatedPlayerId)? CompletePendingConquestWithMinimumTroops()
    {
        if (!HasPendingConquest)
            return null;

        var from = _territories.FirstOrDefault(t => t.Id == PendingConquestFromTerritoryId);
        var to = _territories.FirstOrDefault(t => t.Id == PendingConquestToTerritoryId);
        if (CurrentPlayerId is not { } attackerId || from is null || to?.OwnerId is not { } defeatedPlayerId)
            throw new BusinessRuleException("InvalidGameState", "The pending conquest refers to territories that cannot be found.");

        CompletePendingConquest(attackerId, from, to, 1);
        return (attackerId, defeatedPlayerId);
    }

    public void BeginPendingConquest(Guid playerId, Territory from, Territory to)
    {
        EnsureState(GameState.InProgress, "A conquest can only happen while the game is in progress.");
        if (CurrentPhase != GamePhase.Attack || CurrentPlayerId != playerId)
            throw new BusinessRuleException("NotInAttackPhase", "A conquest can only happen during the active player's Attack phase.");
        PendingConquestFromTerritoryId = from.Id;
        PendingConquestToTerritoryId = to.Id;
        BumpVersion();
    }

    public void CompletePendingConquest(Guid playerId, Territory from, Territory to, int troops)
    {
        EnsureState(GameState.InProgress, "A conquest can only happen while the game is in progress.");
        if (PendingConquestFromTerritoryId != from.Id || PendingConquestToTerritoryId != to.Id)
            throw new BusinessRuleException("NoPendingConquest", "There is no pending conquest for these territories.");
        if (CurrentPlayerId != playerId || CurrentPhase != GamePhase.Attack)
            throw new BusinessRuleException("NotYourTurn", "Only the active player can complete a conquest.");
        var (minTroops, maxTroops) = ConquestTroopLimits(from);
        if (troops < minTroops || troops > maxTroops)
            throw new BusinessRuleException("MustKeepOneTroop", "The origin territory must retain at least one troop.");

        from.RemoveTroops(troops);
        to.TransferOwnership(playerId, troops);
        PendingConquestFromTerritoryId = null;
        PendingConquestToTerritoryId = null;
        BumpVersion();
    }

    /// <summary>
    /// Removes the troops lost in one battle round. Goes through the aggregate so the
    /// version increases even when nothing is conquered, and clients see the new troop counts.
    /// </summary>
    public void ApplyBattleLosses(Territory from, Territory to, BattleResult battle)
    {
        EnsureState(GameState.InProgress, "Battles can only happen while the game is in progress.");
        if (from.GameId != Id || to.GameId != Id)
            throw new BusinessRuleException("TerritoryNotInGame", "The territory is not part of this game.");

        if (battle.AttackerLosses > 0)
            from.RemoveTroops(battle.AttackerLosses);
        if (battle.DefenderLosses > 0)
            to.RemoveTroops(battle.DefenderLosses);
        BumpVersion();
    }

    public bool EliminatePlayer(Guid playerId)
    {
        EnsureState(GameState.InProgress, "A player can only be eliminated while the game is in progress.");
        var player = RequirePlayer(playerId);
        if (player.IsEliminated)
            return false;
        if (_territories.Any(territory => territory.OwnerId == playerId))
            throw new BusinessRuleException("PlayerStillHasTerritories", "A player can only be eliminated after losing all territories.");

        player.Eliminate();
        BumpVersion();
        return true;
    }

    /// <summary>
    /// Eliminates the player only if they no longer own any territory.
    /// Returns false when the player is already eliminated or still has territories.
    /// </summary>
    public bool EliminateIfDefeated(Guid playerId)
    {
        if (_territories.Any(territory => territory.OwnerId == playerId))
            return false;

        return EliminatePlayer(playerId);
    }
}
