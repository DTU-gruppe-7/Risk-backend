using Risk.Domain.Common;
using Risk.Domain.Entities;
using Risk.Domain.Exceptions;

namespace Risk.Domain.Services;

/// <summary>The order of phases in a turn and of players in a round.</summary>
public static class TurnRules
{
    public static GamePhase NextPhase(GamePhase phase) => phase switch
    {
        GamePhase.Deployment => GamePhase.Attack,
        GamePhase.Attack => GamePhase.Fortify,
        GamePhase.Fortify => GamePhase.Deployment,
        _ => throw new BusinessRuleException("InvalidGameState", "The game has an invalid phase.")
    };

    /// <summary>
    /// The active player after <paramref name="currentPlayerId"/> in turn order, wrapping around to the first.
    /// Wrapping around (or starting without a current player) begins a new round.
    /// </summary>
    public static (Player Next, bool StartsNewRound) NextPlayer(IEnumerable<Player> players, Guid? currentPlayerId)
    {
        var active = players
            .Where(player => !player.IsEliminated)
            .OrderBy(player => player.TurnOrder)
            .ToList();
        if (active.Count == 0)
            throw new BusinessRuleException("NoActivePlayers", "There are no active players left.");

        var current = currentPlayerId is null
            ? null
            : active.FirstOrDefault(player => player.Id == currentPlayerId);
        var next = current is null
            ? active[0]
            : active.FirstOrDefault(player => player.TurnOrder > current.TurnOrder) ?? active[0];

        return (next, current is null || next.TurnOrder <= current.TurnOrder);
    }

    /// <summary>The seats 1 to <paramref name="playerCount"/> in random order, one per player.</summary>
    public static IReadOnlyList<int> RandomSeats(int playerCount, Random random)
    {
        var seats = Enumerable.Range(1, playerCount).ToList();
        Shuffling.Shuffle(seats, random);
        return seats;
    }
}
