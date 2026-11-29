using Risk.Application.Exceptions;
using Risk.Application.Interfaces;
using Risk.Application.Interfaces.Repository;
using Risk.Domain.Entities;
using Risk.Domain.Exceptions;
using Risk.Domain.Map;

namespace Risk.Application.Common;

/// <summary>
/// What the current user is allowed to see when a game uses fog of war.
/// Every use case asks here, so the visibility rules exist in one place.
/// </summary>
public sealed class FogOfWar(ICurrentUser currentUser, IMapRepository mapRepository)
{
    public bool IsActive(Game game) => game.Settings?.HasFogOfWar == true;

    /// <summary>The current user's player in this game, or null for a host who is not playing.</summary>
    public Guid? ViewerPlayerId(Game game) =>
        game.FindPlayerByUser(currentUser.UserId)?.Id;

    /// <summary>The territories the current user can see, or null when the game has no fog of war.</summary>
    public async Task<IReadOnlySet<string>?> VisibleTerritoriesAsync(
        Game game, CancellationToken cancellationToken = default)
    {
        if (!IsActive(game))
            return null;

        var viewer = ViewerPlayerId(game)
                     ?? throw new ForbiddenException("NotAPlayer", "You are not a player in this game.");
        var graph = await mapRepository.GetGraphAsync(cancellationToken);
        return VisibleTerritoriesFor(game, graph, viewer);
    }

    /// <summary>
    /// The territories the current user can see, or null when the game has no fog of war. Unlike
    /// <see cref="VisibleTerritoriesAsync"/> a host who only watches is not refused: they see none.
    /// For filtering responses that every participant may fetch.
    /// </summary>
    public async Task<IReadOnlySet<string>?> VisibleToCurrentUserAsync(
        Game game, CancellationToken cancellationToken = default)
    {
        if (!IsActive(game))
            return null;

        var graph = await mapRepository.GetGraphAsync(cancellationToken);
        return VisibleTerritoriesForUser(game, graph, currentUser.UserId);
    }

    /// <summary>
    /// The territories a given player can see, or null when the game has no fog of war.
    /// Takes the viewer explicitly, for callers without a current user (realtime pushes).
    /// </summary>
    public static IReadOnlySet<string>? VisibleTerritoriesFor(Game game, MapGraph graph, Guid viewerPlayerId) =>
        game.Settings?.HasFogOfWar == true
            ? game.BoardOn(graph).VisibleTo(viewerPlayerId)
            : null;

    /// <summary>
    /// The territories a given user can see, or null when the game has no fog of war.
    /// A host who is not playing has no position on the board, so under fog they see nothing
    /// (the REST endpoint refuses them the same way). For realtime pushes, which address users.
    /// </summary>
    public static IReadOnlySet<string>? VisibleTerritoriesForUser(Game game, MapGraph graph, Guid viewerUserId)
    {
        if (game.Settings?.HasFogOfWar != true)
            return null;

        var viewerPlayerId = game.FindPlayerByUser(viewerUserId)?.Id;
        return viewerPlayerId is { } playerId
            ? VisibleTerritoriesFor(game, graph, playerId)
            : new HashSet<string>();
    }

    /// <summary>Rejects a target the player cannot see, so fog cannot be probed by attacking.</summary>
    public void EnsureTargetVisible(Game game, MapGraph graph, Guid playerId, Territory target)
    {
        if (IsActive(game) && !game.BoardOn(graph).VisibleTo(playerId).Contains(target.Identifier))
            throw new BusinessRuleException("TargetHidden", "The target territory is hidden by fog of war.");
    }
}
