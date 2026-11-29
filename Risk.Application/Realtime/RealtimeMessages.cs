using Risk.Application.Games;
using Risk.Application.Territories;

namespace Risk.Application.Realtime;

// Messages sent over the game hub.

/// <summary>
/// Pushed to clients over the game hub after every change: the same shapes as
/// <c>GET /api/games/{id}</c> and <c>GET /api/games/{id}/territories</c>, filtered for the receiver.
/// </summary>
/// <param name="Game">The game as the receiver may see it.</param>
/// <param name="Territories">The territories the receiver may see, ordered by identifier.</param>
public sealed record GameUpdateMessage(GameDetailResponse Game, IReadOnlyList<TerritoryResponse> Territories);

/// <summary>
/// The territories the current player has picked, sent over the game hub as a visual hint for the
/// other players. Ids are territory state ids (<see cref="TerritoryResponse.Id"/>). Both null clears the selection.
/// </summary>
public sealed record SelectTerritoriesRequest(Guid? SourceTerritoryId, Guid? TargetTerritoryId);

/// <summary>
/// Pushed over the game hub when the current player's selection changes. Under fog of war a territory
/// the receiver cannot see is sent as null.
/// </summary>
/// <param name="PlayerId">The selecting player's id (<see cref="Games.PlayerSummaryResponse.Id"/>), not the user id.</param>
public sealed record TerritorySelectionDto(
    Guid GameId, Guid PlayerId, Guid? SourceTerritoryId, Guid? TargetTerritoryId);
