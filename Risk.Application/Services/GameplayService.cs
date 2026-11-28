using Risk.Application.Common;
using Risk.Application.DTOs;
using Risk.Application.Exceptions;
using Risk.Application.Games;
using Risk.Application.Interfaces;
using Risk.Application.Interfaces.Repository;
using Risk.Application.Interfaces.Services;
using Risk.Domain.Entities;
using Risk.Domain.Exceptions;
using Risk.Domain.Map;
using Risk.Domain.Services;

namespace Risk.Application.Services;

public sealed class GameplayService(
    GameAccess access,
    IMapRepository mapRepository,
    ConquestResolver conquestResolver,
    FogOfWar fogOfWar,
    IUnitOfWork unitOfWork,
    IDiceRoller diceRoller,
    AttackRollFeed attackRolls) : IGameplayService
{
    public async Task<AttackResultDto> AttackAsync(
        AttackDto dto, CancellationToken cancellationToken = default)
    {
        var context = await ValidateAttackPrerequisitesAsync(
            dto.GameId, dto.FromTerritoryId, dto.ToTerritoryId, cancellationToken);

        if (dto.AttackingTroopsCount is < 1 or > BattleService.MaxAttackerDice)
            throw new DomainValidationException("Must attack with 1, 2, or 3 troops.");
        if (dto.AttackingTroopsCount >= context.From.TroopCount)
            throw new BusinessRuleException("Originating territory must retain at least 1 troop.");

        // Validated before rolling: a conquest only happens when the attacker loses no troops,
        // so the origin's troop count is already final here. Rejecting after the roll would
        // reveal the outcome and let the player re-roll.
        if (dto.MovingTroopsCount is { } requestedMove &&
            (requestedMove < dto.AttackingTroopsCount ||
             requestedMove > context.From.TroopCount - 1))
        {
            throw new DomainValidationException(
                $"Conquest requires moving between {dto.AttackingTroopsCount} and " +
                $"{context.From.TroopCount - 1} troops.");
        }

        // Read before the losses are applied: the others' dice start from the board as it was.
        var fromTroopsBefore = context.From.TroopCount;
        var toTroopsBefore = context.To.TroopCount;
        var defenderPlayerId = context.To.OwnerId;

        var attackerDice = diceRoller.Roll(dto.AttackingTroopsCount);
        var defenderDice = diceRoller.Roll(BattleService.DefenderDiceFor(context.To.TroopCount));
        var battle = BattleService.Fight(attackerDice, defenderDice);
        var round = new BlitzRoundDto(
            AttackerDice: battle.SortedAttackerDice,
            DefenderDice: battle.SortedDefenderDice,
            AttackerLosses: battle.AttackerLosses,
            DefenderLosses: battle.DefenderLosses,
            Comparisons: DiceComparisonDto.From(battle));

        context.Game.ApplyBattleLosses(context.From, context.To, battle);

        var conquered = context.To.TroopCount == 0;
        var troopsMoved = 0;
        if (conquered && dto.MovingTroopsCount is null)
        {
            // Same flow as blitz: the attacker finishes via /conquest.
            context.Game.BeginPendingConquest(context.PlayerId, context.From, context.To);
        }
        else if (conquered)
        {
            troopsMoved = dto.MovingTroopsCount!.Value;
            context.Game.BeginPendingConquest(context.PlayerId, context.From, context.To);
            await FinishConquestAsync(
                context.Game, context.PlayerId, context.From, context.To, troopsMoved,
                cancellationToken);
        }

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
                "Originating territory must have at least 2 troops to initiate an attack.");

        var rounds = new List<BlitzRoundDto>();
        var totalAttackerLosses = 0;
        var totalDefenderLosses = 0;

        while (context.From.TroopCount > 1 && context.To.TroopCount > 0)
        {
            var attackerDice = diceRoller.Roll(BattleService.AttackerDiceFor(context.From.TroopCount));
            var defenderDice = diceRoller.Roll(BattleService.DefenderDiceFor(context.To.TroopCount));
            var battle = BattleService.Fight(attackerDice, defenderDice);

            context.Game.ApplyBattleLosses(context.From, context.To, battle);
            totalAttackerLosses += battle.AttackerLosses;
            totalDefenderLosses += battle.DefenderLosses;
            rounds.Add(new BlitzRoundDto(
                AttackerDice: battle.SortedAttackerDice,
                DefenderDice: battle.SortedDefenderDice,
                AttackerLosses: battle.AttackerLosses,
                DefenderLosses: battle.DefenderLosses,
                Comparisons: DiceComparisonDto.From(battle)));
        }

        var conquered = context.To.TroopCount == 0;
        var troopsMoved = 0;
        if (conquered)
        {
            if (dto.MovingTroopsCount is null)
            {
                context.Game.BeginPendingConquest(
                    context.PlayerId, context.From, context.To);
            }
            else
            {
                troopsMoved = dto.MovingTroopsCount.Value;
                context.Game.BeginPendingConquest(
                    context.PlayerId, context.From, context.To);
                await FinishConquestAsync(
                    context.Game, context.PlayerId, context.From, context.To, troopsMoved,
                    cancellationToken);
            }
        }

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
        var from = FindTerritory(game, dto.FromTerritoryId, "Origin territory");
        var to = FindTerritory(game, dto.ToTerritoryId, "Target territory");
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
                "Attacks can only be initiated while the game is in progress.");
        if (game.CurrentPhase != GamePhase.Attack)
            throw new BusinessRuleException(
                "Attacks can only be initiated during the Attack phase.");

        var player = access.RequireCurrentPlayer(game);
        game.EnsureNoPendingConquest();
        game.EnsureCurrentTurn(player.Id);

        var from = FindTerritory(game, fromTerritoryId, "Attacking territory");
        var to = FindTerritory(game, toTerritoryId, "Defending territory");
        if (from.OwnerId != player.Id)
            throw new BusinessRuleException(
                "Attacking player does not own the originating territory.");
        if (to.OwnerId == player.Id)
            throw new BusinessRuleException("Cannot attack your own territory.");

        var graph = await mapRepository.GetGraphAsync(cancellationToken);
        fogOfWar.EnsureTargetVisible(game, graph, player.Id, to);
        if (!game.BoardOn(graph).CanAttack(from.Identifier, to.Identifier, player.Id))
            throw new BusinessRuleException(
                "The attack is not allowed from the selected territories.");

        return new AttackContext(game, from, to, player.Id);
    }

    private static Territory FindTerritory(
        Game game, Guid territoryId, string name) =>
        game.Territories.FirstOrDefault(territory => territory.Id == territoryId)
        ?? throw new NotFoundException(name, territoryId);

    /// <summary>Moves the troops in and lets the resolver apply everything that follows from the conquest.</summary>
    private async Task<ConquestOutcome> FinishConquestAsync(
        Game game, Guid playerId, Territory from, Territory to, int troops,
        CancellationToken cancellationToken)
    {
        var defeatedPlayerId = to.OwnerId
                               ?? throw new BusinessRuleException(
                                   "A conquered territory must have an owner.");
        game.CompletePendingConquest(playerId, from, to, troops);
        return await conquestResolver.ResolveAsync(
            game, playerId, defeatedPlayerId, cancellationToken);
    }

    private sealed record AttackContext(
        Game Game, Territory From, Territory To, Guid PlayerId);
}
