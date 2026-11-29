using Risk.Application.Games;
using Risk.Domain.Entities;

namespace Risk.Application.Common;

/// <summary>Builds the game as the current user may see it, for every use case that answers with the game.</summary>
public sealed class GameResponses(FogOfWar fogOfWar, ForcedCardTradeGuard forcedCardTrade)
{
    /// <summary>The game filtered by fog of war, with whether the current player must trade cards.</summary>
    public async Task<GameDetailResponse> DetailAsync(Game game, CancellationToken ct = default) =>
        GameDetailResponse.From(
            game,
            await fogOfWar.VisibleToCurrentUserAsync(game, ct),
            await forcedCardTrade.CurrentPlayerHandSizeAsync(game, ct));
}
