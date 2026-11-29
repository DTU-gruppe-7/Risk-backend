using Risk.Application.Games;
using Risk.Application.Realtime;

namespace Risk.Application.Gameplay;

/// <summary>
/// A single attack roll (not a blitz), so the other participants can watch the dice too. Sent right
/// before the <see cref="GameUpdateMessage"/> for the same change, so a client can hold the result back
/// on the board until its dice have shown it. Territory ids are state ids, like in the game's requests.
/// </summary>
/// <param name="FromTroopsBefore">Troops in the attacking territory just before the roll.</param>
/// <param name="ToTroopsBefore">Troops in the attacked territory just before the roll.</param>
/// <param name="DefenderPlayerId">Who owned the attacked territory before the roll.</param>
public sealed record AttackRolledMessage(
    Guid GameId,
    Guid AttackerPlayerId,
    Guid? DefenderPlayerId,
    Guid FromTerritoryId,
    Guid ToTerritoryId,
    int FromTroopsBefore,
    int ToTroopsBefore,
    BlitzRoundDto Round,
    bool TerritoryConquered);

/// <summary>
/// Attack rolls made in the current request, waiting to be announced. A use case adds a roll before it
/// saves, and <see cref="GameUpdatePublisher"/> takes it once the change is saved, so a roll that was
/// never saved is never shown.
/// </summary>
public sealed class AttackRollFeed
{
    private readonly List<AttackRolledMessage> _rolls = [];

    public void Add(AttackRolledMessage roll) => _rolls.Add(roll);

    /// <summary>The rolls for the game, in the order they were made. They are removed from the feed.</summary>
    public IReadOnlyList<AttackRolledMessage> TakeFor(Guid gameId)
    {
        var rolls = _rolls.Where(roll => roll.GameId == gameId).ToList();
        _rolls.RemoveAll(roll => roll.GameId == gameId);
        return rolls;
    }
}
