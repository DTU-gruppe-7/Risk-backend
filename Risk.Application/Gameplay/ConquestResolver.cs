using Risk.Application.Interfaces.Repository;
using Risk.Domain.Entities;
using Risk.Domain.Exceptions;

namespace Risk.Application.Gameplay;

/// <summary>
/// Everything that follows once a territory has changed hands: eliminating the defeated player
/// and taking over their cards, noting that the attacker has earned a card and checking for a winner.
/// Attacks, blitz attacks and manually completed conquests all end here, so the rules exist once.
/// <para>
/// The card earned by conquering is not handed out here but when the turn ends (official rule,
/// <see cref="AwardConquestCardAsync"/>), so it can never be traded in the turn it was earned.
/// Cards taken over from an eliminated player are the exception: they change hands right away.
/// </para>
/// </summary>
public sealed class ConquestResolver(
    IBonusCardRepository bonusCards,
    IMissionCardRepository missionCards,
    IMapRepository mapRepository)
{
    public async Task ResolveAsync(
        Game game, Guid attackerId, Guid defeatedPlayerId, CancellationToken cancellationToken = default)
    {
        var attackerHand = (await bonusCards.GetByPlayerIdAsync(game.Id, attackerId, cancellationToken)).Count;

        var takenCards = await EliminateAsync(game, defeatedPlayerId, attackerId, cancellationToken);
        var eliminated = takenCards is not null;
        attackerHand += takenCards ?? 0;

        game.RecordConquest(attackerId);

        await EvaluateVictoryAsync(game, attackerId, cancellationToken);

        // Taking over an eliminated player's cards can leave the attacker with a hand that has to be
        // traded down: back to Deployment, then they place the new troops freely and attack again.
        if (eliminated &&
            game.State == GameState.InProgress &&
            attackerHand >= Game.ForcedCardTradeThreshold)
        {
            game.ReturnToDeploymentForCardTrade();
        }
    }

    /// <summary>Returns the number of cards taken over, or null when nobody was eliminated.</summary>
    private async Task<int?> EliminateAsync(
        Game game, Guid defeatedPlayerId, Guid attackerId, CancellationToken cancellationToken)
    {
        if (!game.EliminateIfDefeated(defeatedPlayerId))
            return null;

        var defeatedCards = await bonusCards.GetByPlayerIdAsync(
            game.Id, defeatedPlayerId, cancellationToken);
        foreach (var card in defeatedCards)
            card.AssignToPlayer(attackerId);

        var mission = await missionCards.GetByPlayerIdAsync(
            game.Id, defeatedPlayerId, cancellationToken);
        mission?.ReleaseFromPlayer();

        return defeatedCards.Count;
    }

    /// <summary>
    /// Hands out the card for conquering at least one territory this turn. Call it once per turn,
    /// when the turn ends but before it passes on to the next player. Returns false when no card was
    /// earned or the draw pile is empty.
    /// </summary>
    public async Task<bool> AwardConquestCardAsync(
        Game game, Guid playerId, CancellationToken cancellationToken = default)
    {
        var player = game.FindPlayer(playerId)
                     ?? throw new BusinessRuleException("PlayerNotInGame", "The player is not part of the game.");
        if (game.CurrentPlayerId != player.Id)
            throw new BusinessRuleException("NotYourTurn", "Only the player whose turn it is can receive the conquest card.");

        if (!game.HasConqueredTerritoryThisTurn)
            return false;

        var card = await bonusCards.GetNextUnassignedAsync(game.Id, cancellationToken);
        if (card is null)
            return false;

        card.AssignToPlayer(player.Id);
        return true;
    }

    private async Task EvaluateVictoryAsync(
        Game game, Guid playerId, CancellationToken cancellationToken)
    {
        // Taking the whole board always wins, also with missions on and in the first round.
        if (game.ControlsAllTerritories(playerId))
        {
            game.DeclareWinner(playerId);
            return;
        }

        await TryWinByMissionAsync(game, playerId, cancellationToken);
    }

    /// <summary>
    /// Checks the mission of the player whose turn has just started. A mission can be fulfilled
    /// before mission victory is allowed (the first round), and owning the territories does not
    /// change without a conquest, so without this check the player would only win after conquering
    /// yet another territory. Call it right after the turn has passed on.
    /// </summary>
    public async Task EvaluateMissionAtTurnStartAsync(Game game, CancellationToken cancellationToken = default)
    {
        if (game.State != GameState.InProgress || game.CurrentPlayerId is not { } playerId)
            return;

        await TryWinByMissionAsync(game, playerId, cancellationToken);
    }

    private async Task TryWinByMissionAsync(Game game, Guid playerId, CancellationToken cancellationToken)
    {
        if (game.Settings?.HasMissions != true)
            return;

        var mission = await missionCards.GetByPlayerIdAsync(game.Id, playerId, cancellationToken);
        if (mission is null)
            return;

        var map = await mapRepository.GetGraphAsync(cancellationToken);
        if (!mission.CanBeCompleted(game, map))
            return;

        game.WinByMission(mission, map);
    }
}
