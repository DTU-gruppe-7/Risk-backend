using Risk.Application.Exceptions;
using Risk.Domain.Entities;

namespace Risk.Application.Common;

public static class GameTerritories
{
    /// <summary>The game's territory with the given state id, or a 404 naming what was looked for.</summary>
    /// <param name="name">What the territory is in the request, e.g. "Origin territory".</param>
    public static Territory RequireTerritory(this Game game, Guid territoryId, string name = "Territory") =>
        game.FindTerritory(territoryId) ?? throw new NotFoundException(name, territoryId);
}
