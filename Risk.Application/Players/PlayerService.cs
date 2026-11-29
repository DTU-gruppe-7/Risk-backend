using Risk.Application.Common;
using Risk.Application.Exceptions;
using Risk.Application.Interfaces;
using Risk.Domain.Entities;

namespace Risk.Application.Players;

/// <summary>
/// Joining and leaving a game in the lobby. Players are part of the <see cref="Game"/>
/// aggregate, so every change goes through the game and its rules.
/// </summary>
public sealed class PlayerService(
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    GameAccess access)
{
    /// <summary>Joins the game as the current user.</summary>
    public async Task<PlayerDetailResponse> JoinAsync(Guid gameId, JoinGameRequest request, CancellationToken ct = default)
    {
        var game = await access.RequireGameAsync(gameId, ct);
        var player = game.AddPlayer(currentUser.UserId, request.Color);

        await unitOfWork.SaveChangesAsync(ct);
        return PlayerDetailResponse.From(player);
    }

    /// <summary>Removes the player from the game. Only the player themselves may leave.</summary>
    public async Task LeaveAsync(Guid gameId, Guid id, CancellationToken ct = default)
    {
        var game = await access.RequireGameAsync(gameId, ct);
        var player = RequirePlayer(game, id);
        if (player.UserId != currentUser.UserId)
            throw new ForbiddenException("LeaveOnlySelf", "You can only remove yourself from a game.");

        game.RemovePlayer(id);
        await unitOfWork.SaveChangesAsync(ct);
    }

    private static Player RequirePlayer(Game game, Guid id) =>
        game.FindPlayer(id) ?? throw new NotFoundException("Player", id);
}
