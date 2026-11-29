using Risk.Domain.Exceptions;
using Risk.Domain.Services;

namespace Risk.Domain.Entities;

/// <summary>Bonus cards: trading sets and the forced trade at five cards.</summary>
public sealed partial class Game
{
    /// <summary>
    /// Trades three cards. The set's value (by the game's <see cref="CardTradeMode"/>) goes to the
    /// player's reserve. If a card shows a territory the player owns, 2 extra troops are placed
    /// directly on it, at most once per turn (official rule). With several matches, the first card in
    /// <paramref name="cards"/> wins, so the caller decides by the order it passes them in.
    /// </summary>
    public CardTradeResult TradeBonusCards(Guid playerId, IReadOnlyList<BonusCard> cards)
    {
        EnsureState(GameState.InProgress, "Cards can only be traded while the game is in progress.");
        if (CurrentPlayerId != playerId || CurrentPhase != GamePhase.Deployment)
            throw new BusinessRuleException("TradeOnlyInDeployment", "Cards can only be traded during the current player's Deployment phase.");
        if (!CardTradeRules.IsOwnUnusedSet(playerId, cards))
            throw new BusinessRuleException("CardsNotInHand", "You must trade three unused cards from your own hand.");
        if (!CardTradeRules.IsValidSet(cards))
            throw new BusinessRuleException("InvalidCardSet", "The selected cards do not form a valid combination.");

        var result = PreviewCardTrade(playerId, cards)!;
        foreach (var card in cards)
            card.MarkAsUsed();
        RequirePlayer(playerId).AddReinforcements(result.ReserveTroops);
        if (result.BonusTerritoryId is { } bonusTerritoryId)
        {
            _territories.Single(territory => territory.Id == bonusTerritoryId).AddTroops(result.BonusTroops);
            HasReceivedTerritoryBonusThisTurn = true;
        }

        BonusCardTradeCount++;
        BumpVersion();
        return result;
    }

    /// <summary>
    /// What trading <paramref name="cards"/> would give the player now, without changing anything, or
    /// null when they are not three unused cards from the player's hand forming a valid set. Not limited to
    /// the player's Deployment phase, so a hand can be looked at any time; <see cref="TradeBonusCards"/>
    /// uses the same calculation, so the preview and the real trade cannot differ.
    /// </summary>
    public CardTradeResult? PreviewCardTrade(Guid playerId, IReadOnlyList<BonusCard> cards)
    {
        // The once-per-turn limit only concerns the turn under way; another player's preview looks ahead to their own.
        var bonusAlreadyGiven = CurrentPlayerId == playerId && HasReceivedTerritoryBonusThisTurn;
        return CardTradeRules.Evaluate(
            playerId, cards, Settings?.CardTradeMode ?? CardTradeMode.Progressive, BonusCardTradeCount,
            _territories, territoryBonusAvailable: !bonusAlreadyGiven);
    }

    /// <summary>What the next sets traded in this game will give, the next one first (empty in fixed mode).</summary>
    public IReadOnlyList<int> UpcomingCardTradeValues(int count) =>
        CardTradeRules.UpcomingValues(Settings?.CardTradeMode ?? CardTradeMode.Progressive, BonusCardTradeCount, count);

    /// <summary>The number of bonus cards at which a player must trade before continuing.</summary>
    public const int ForcedCardTradeThreshold = 5;

    /// <summary>
    /// A player holding five or more cards must trade down in the Deployment phase before
    /// placing troops or moving on. Outside Deployment nothing is blocked, so a player can
    /// never be locked out of the turn by the size of their hand.
    /// </summary>
    public void EnsureNoForcedCardTrade(int handSize)
    {
        if (HandForcesCardTrade(handSize))
            throw new BusinessRuleException(
                "MustTradeCards", "Players with five or more cards must trade in cards before continuing.");
    }

    /// <summary>
    /// Whether the player must trade cards before going on: it is their turn and
    /// <see cref="EnsureNoForcedCardTrade"/> would refuse them.
    /// </summary>
    public bool MustTradeCards(Guid playerId, int handSize) =>
        CurrentPlayerId == playerId && HandForcesCardTrade(handSize);

    private bool HandForcesCardTrade(int handSize) =>
        CurrentPhase == GamePhase.Deployment && handSize >= ForcedCardTradeThreshold;

    /// <summary>
    /// Sends the active player back to Deployment so they can trade in cards they took over
    /// from an eliminated player. They place the new troops freely and can then attack again.
    /// </summary>
    public void ReturnToDeploymentForCardTrade()
    {
        EnsureState(GameState.InProgress, "Cards can only be traded while the game is in progress.");
        if (CurrentPhase != GamePhase.Attack)
            throw new BusinessRuleException("NotInAttackPhase", "Only an active Attack phase can return to Deployment.");
        EnsureNoPendingConquest();

        CurrentPhase = GamePhase.Deployment;
        BumpVersion();
    }
}
