using Risk.Application.Common;
using Risk.Application.Games;
using Risk.Application.Interfaces;
using Risk.Application.Interfaces.Repository;
using Risk.Application.Territories;
using Risk.Domain.Entities;

namespace Risk.Application.Gameplay;

/// <summary>
/// The moves of a turn outside combat: deploying troops, ending a phase and fortifying.
/// Attacks live in <see cref="CombatService"/>.
/// </summary>
public sealed class TurnService(
    GameAccess access,
    IMapRepository map,
    IUnitOfWork unitOfWork,
    ForcedCardTradeGuard forcedCardTrade,
    ConquestResolver conquestResolver,
    GameResponses responses)
{
    public async Task<TerritoryResponse> DeployTroopsAsync(
        Guid gameId, Guid territoryId, DeployTroopsRequest request, CancellationToken ct = default)
    {
        var game = await access.RequireParticipantWithDetailsAsync(gameId, ct);
        var territory = game.RequireTerritory(territoryId);
        var player = access.RequireCurrentPlayer(game);

        await forcedCardTrade.EnsureCompletedAsync(game, player.Id, ct);
        game.DeployTroops(player.Id, territory, request.Troops);

        await unitOfWork.SaveChangesAsync(ct);
        return TerritoryResponse.From(territory);
    }

    public async Task<GameDetailResponse> CompletePhaseAsync(Guid gameId, SetPhaseRequest request, CancellationToken ct = default)
    {
        var game = await access.RequireParticipantWithDetailsAsync(gameId, ct);
        var graph = await map.GetGraphAsync(ct);
        var player = access.RequireCurrentPlayer(game);
        await forcedCardTrade.EnsureCompletedAsync(game, player.Id, ct);

        await AwardConquestCardIfTurnEndsAsync(game, player.Id, ct);
        game.EndPhase(player.Id, request.Phase, graph, DateTimeOffset.UtcNow);

        // Ending the Fortify phase passes the turn on.
        if (request.Phase == GamePhase.Deployment)
            await conquestResolver.EvaluateMissionAtTurnStartAsync(game, ct);

        await unitOfWork.SaveChangesAsync(ct);
        return await responses.DetailAsync(game, ct);
    }

    public async Task<GameDetailResponse> FortifyAsync(Guid gameId, FortifyRequest request, CancellationToken ct = default)
    {
        var game = await access.RequireParticipantWithDetailsAsync(gameId, ct);
        var graph = await map.GetGraphAsync(ct);
        var player = access.RequireCurrentPlayer(game);
        var from = game.RequireTerritory(request.FromTerritoryId, "Origin territory");
        var to = game.RequireTerritory(request.ToTerritoryId, "Destination territory");

        // Fortifying ends the turn.
        await AwardConquestCardIfTurnEndsAsync(game, player.Id, ct);
        game.Fortify(player.Id, from, to, request.Troops, graph, DateTimeOffset.UtcNow);
        await conquestResolver.EvaluateMissionAtTurnStartAsync(game, ct);

        await unitOfWork.SaveChangesAsync(ct);
        return await responses.DetailAsync(game, ct);
    }

    /// <summary>
    /// The card for conquering is handed out when the turn ends (official rule), which happens from the
    /// Fortify phase. It must be given before the turn passes on, while the game still knows whether the
    /// player conquered. Only for the player whose turn it is, so anyone else gets the usual errors from
    /// the game. If the action then fails, nothing is saved.
    /// </summary>
    private async Task AwardConquestCardIfTurnEndsAsync(Game game, Guid playerId, CancellationToken ct)
    {
        if (game.CurrentPhase == GamePhase.Fortify && game.CurrentPlayerId == playerId)
            await conquestResolver.AwardConquestCardAsync(game, playerId, ct);
    }
}
