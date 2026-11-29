using Risk.Application.Common;
using Risk.Application.Interfaces;
using Risk.Application.Interfaces.Repository;
using Risk.Application.Interfaces.Services;
using Risk.Application.Realtime;
using Risk.Domain.Entities;
using Risk.Domain.Exceptions;
using Risk.Domain.Map;
using Risk.Domain.Services;

namespace Risk.Application.Gameplay;

/// <summary>Attacks: a single roll, a blitz, and moving troops into a conquered territory.</summary>
public sealed class CombatService(
    GameAccess access,
    IMapRepository mapRepository,
    ConquestResolver conquestResolver,
    FogOfWar fogOfWar,
    IUnitOfWork unitOfWork,
    IDiceRoller diceRoller,
    AttackRollFeed attackRolls)
{
    public async Task<AttackResultDto> AttackAsync(
        AttackDto dto, CancellationToken cancellationToken = default)
    {
        var context = await ValidateAttackPrerequisitesAsync(
            dto.GameId, dto.FromTerritoryId, dto.ToTerritoryId, cancellationToken);

        if (dto.AttackingTroopsCount is < 1 or > BattleRules.MaxAttackerDice)
            throw new DomainValidationException("InvalidAttackDice", "Must attack with 1, 2, or 3 troops.");
        if (dto.AttackingTroopsCount >= context.From.TroopCount)
            throw new BusinessRuleException("MustKeepOneTroop", "Originating territory must retain at least 1 troop.");

        // Validated before rolling: a conquest only happens when the attacker loses no troops,
        // so the origin's troop count is already final here. Rejecting after the roll would
        // reveal the outcome and let the player re-roll.
        if (dto.MovingTroopsCount is { } requestedMove &&
            (requestedMove < dto.AttackingTroopsCount ||
             requestedMove > context.From.TroopCount - 1))
        {
            throw new DomainValidationException(
                "InvalidConquestMove", $"Conquest requires moving between {dto.AttackingTroopsCount} and " +
                $"{context.From.TroopCount - 1} troops.");
        }

        // Read before the losses are applied: the others' dice start from the board as it was.
        var fromTroopsBefore = context.From.TroopCount;
        var toTroopsBefore = context.To.TroopCount;
        var defenderPlayerId = context.To.OwnerId;

        var attackerDice = diceRoller.Roll(dto.AttackingTroopsCount);
        var defenderDice = diceRoller.Roll(BattleRules.DefenderDiceFor(context.To.TroopCount));
        var battle = BattleRules.Fight(attackerDice, defenderDice);
        var round = BlitzRoundDto.From(battle);

        context.Game.ApplyBattleLosses(context.From, context.To, battle);

        var conquered = context.To.TroopCount == 0;
        var troopsMoved = conquered
            ? await ConquerAsync(context, dto.MovingTroopsCount, cancellationToken)
            : 0;

        // Announced to the other participants once the change is saved (see GameUpdatePublisher).
        attackRolls.Add(new AttackRolledMessage(
            context.Game.Id, context.PlayerId, defenderPlayerId, context.From.Id, context.To.Id,
            fromTroopsBefore, toTroopsBefore, round, conquered));
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new AttackResultDto(
            AttackerLosses: battle.AttackerLosses,
            DefenderLosses: battle.DefenderLosses,
            AttackerDice: round.AttackerDice,
            DefenderDice: round.DefenderDice,
            Comparisons: round.Comparisons,
            TerritoryConquered: conquered,
            TroopsMoved: troopsMoved);
    }

    public async Task<BlitzResultDto> BlitzAttackAsync(
        BlitzAttackDto dto, CancellationToken cancellationToken = default)
    {
        var context = await ValidateAttackPrerequisitesAsync(
            dto.GameId, dto.FromTerritoryId, dto.ToTerritoryId, cancellationToken);

        if (context.From.TroopCount <= 1)
            throw new BusinessRuleException(
                "AttackNeedsTwoTroops", "Originating territory must have at least 2 troops to initiate an attack.");

        var rounds = new List<BlitzRoundDto>();
        var totalAttackerLosses = 0;
        var totalDefenderLosses = 0;

        while (context.From.TroopCount > 1 && context.To.TroopCount > 0)
        {
            var attackerDice = diceRoller.Roll(BattleRules.AttackerDiceFor(context.From.TroopCount));
            var defenderDice = diceRoller.Roll(BattleRules.DefenderDiceFor(context.To.TroopCount));
            var battle = BattleRules.Fight(attackerDice, defenderDice);

            context.Game.ApplyBattleLosses(context.From, context.To, battle);
            totalAttackerLosses += battle.AttackerLosses;
            totalDefenderLosses += battle.DefenderLosses;
            rounds.Add(BlitzRoundDto.From(battle));
        }

        var conquered = context.To.TroopCount == 0;
        var troopsMoved = conquered
            ? await ConquerAsync(context, dto.MovingTroopsCount, cancellationToken)
            : 0;

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new BlitzResultDto(
            TotalAttackerLosses: totalAttackerLosses,
            TotalDefenderLosses: totalDefenderLosses,
            TerritoryConquered: conquered,
            RemainingAttackingTerritoryTroops: context.From.TroopCount,
            RemainingDefendingTerritoryTroops: context.To.TroopCount,
            Rounds: rounds,
            TroopsMoved: troopsMoved);
    }

    public async Task CompleteConquestAsync(
        CompleteConquestDto dto, CancellationToken cancellationToken = default)
    {
        var game = await access.RequireParticipantWithDetailsAsync(
            dto.GameId, cancellationToken);
        var playerId = access.RequireCurrentPlayer(game).Id;
        var from = game.RequireTerritory(dto.FromTerritoryId, "Origin territory");
        var to = game.RequireTerritory(dto.ToTerritoryId, "Target territory");
        var graph = await mapRepository.GetGraphAsync(cancellationToken);
        fogOfWar.EnsureTargetVisible(game, graph, playerId, to);

        await FinishConquestAsync(game, playerId, from, to, dto.MovingTroopsCount, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task<AttackContext> ValidateAttackPrerequisitesAsync(
        Guid gameId,
        Guid fromTerritoryId,
        Guid toTerritoryId,
        CancellationToken cancellationToken)
    {
        var game = await access.RequireParticipantWithDetailsAsync(
            gameId, cancellationToken);

        if (game.State != GameState.InProgress)
            throw new BusinessRuleException(
                "GameNotInProgress", "Attacks can only be initiated while the game is in progress.");
        if (game.CurrentPhase != GamePhase.Attack)
            throw new BusinessRuleException(
                "NotInAttackPhase", "Attacks can only be initiated during the Attack phase.");

        var player = access.RequireCurrentPlayer(game);
        game.EnsureNoPendingConquest();
        game.EnsureCurrentTurn(player.Id);

        var from = game.RequireTerritory(fromTerritoryId, "Attacking territory");
        var to = game.RequireTerritory(toTerritoryId, "Defending territory");
        if (from.OwnerId != player.Id)
            throw new BusinessRuleException(
                "AttackFromOwnTerritory", "Attacking player does not own the originating territory.");
        if (to.OwnerId == player.Id)
            throw new BusinessRuleException("AttackOwnTerritory", "Cannot attack your own territory.");

        var graph = await mapRepository.GetGraphAsync(cancellationToken);
        fogOfWar.EnsureTargetVisible(game, graph, player.Id, to);
        if (!game.BoardOn(graph).CanAttack(from.Identifier, to.Identifier, player.Id))
            throw new BusinessRuleException(
                "InvalidAttack", "The attack is not allowed from the selected territories.");

        return new AttackContext(game, from, to, player.Id);
    }

    /// <summary>
    /// Starts the conquest of the emptied territory. Without a troop count it stays pending and the
    /// attacker finishes it via /conquest; with one it is completed at once. Returns the troops moved in.
    /// </summary>
    private async Task<int> ConquerAsync(AttackContext context, int? movingTroops, CancellationToken cancellationToken)
    {
        context.Game.BeginPendingConquest(context.PlayerId, context.From, context.To);
        if (movingTroops is not { } troops)
            return 0;

        await FinishConquestAsync(context.Game, context.PlayerId, context.From, context.To, troops, cancellationToken);
        return troops;
    }

    /// <summary>Moves the troops in and lets the resolver apply everything that follows from the conquest.</summary>
    private async Task FinishConquestAsync(
        Game game, Guid playerId, Territory from, Territory to, int troops,
        CancellationToken cancellationToken)
    {
        var defeatedPlayerId = to.OwnerId
                               ?? throw new BusinessRuleException(
                                   "InvalidGameState", "A conquered territory must have an owner.");
        game.CompletePendingConquest(playerId, from, to, troops);
        await conquestResolver.ResolveAsync(
            game, playerId, defeatedPlayerId, cancellationToken);
    }

    private sealed record AttackContext(
        Game Game, Territory From, Territory To, Guid PlayerId);
}
