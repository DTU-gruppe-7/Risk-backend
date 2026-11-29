using Risk.Application.Common;
using Risk.Application.Interfaces;
using Risk.Application.Interfaces.Repository;

namespace Risk.Application.Cards;

/// <summary>Use cases for secret mission cards.</summary>
public sealed class MissionCardService(
    IMissionCardRepository cards,
    ICurrentUser currentUser,
    GameAccess access)
{
    /// <summary>
    /// The current user's own mission cards in the game. Missions are secret,
    /// so other players' cards are never returned.
    /// </summary>
    public async Task<IReadOnlyList<MissionCardResponse>> GetMineAsync(Guid gameId, CancellationToken ct = default)
    {
        var game = await access.RequireParticipantAsync(gameId, ct);
        var me = game.FindPlayerByUser(currentUser.UserId);
        if (me is null) return [];

        var list = await cards.GetByGameIdAsync(gameId, me.Id, ct);
        return list.Select(MissionCardResponse.From).ToList();
    }
}
