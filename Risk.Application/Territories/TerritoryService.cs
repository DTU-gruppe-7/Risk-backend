using Risk.Application.Common;
using Risk.Application.Exceptions;
using Risk.Domain.Entities;

namespace Risk.Application.Territories;

/// <summary>
/// Reads the board. Territories are part of the <see cref="Game"/> aggregate, so they are read from
/// the loaded game. Moves on the board live in <see cref="Gameplay.TurnService"/>.
/// </summary>
public sealed class TerritoryService(GameAccess access, FogOfWar fogOfWar)
{
    public async Task<IReadOnlyList<TerritoryResponse>> GetAllAsync(Guid gameId, Guid? ownerId, CancellationToken ct = default)
    {
        var game = await access.RequireParticipantWithDetailsAsync(gameId, ct);
        var visible = await fogOfWar.VisibleTerritoriesAsync(game, ct);

        return game.Territories
            .Where(territory => ownerId is null || territory.OwnerId == ownerId)
            .Where(territory => visible is null || visible.Contains(territory.Identifier))
            .OrderBy(territory => territory.Identifier)
            .Select(TerritoryResponse.From)
            .ToList();
    }

    public async Task<TerritoryResponse> GetByIdAsync(Guid gameId, Guid id, CancellationToken ct = default)
    {
        var game = await access.RequireParticipantWithDetailsAsync(gameId, ct);
        var territory = game.RequireTerritory(id);
        var visible = await fogOfWar.VisibleTerritoriesAsync(game, ct);
        if (visible is not null && !visible.Contains(territory.Identifier))
            throw new NotFoundException("Territory", id);

        return TerritoryResponse.From(territory);
    }
}
