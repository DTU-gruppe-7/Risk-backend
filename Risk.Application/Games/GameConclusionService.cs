using Risk.Application.Interfaces;
using Risk.Application.Interfaces.Repository;
using Risk.Domain.Entities;

namespace Risk.Application.Games;

/// <summary>
/// Finishes won games that have waited <see cref="Game.ConclusionTimeout"/> for their players to see the
/// result, so a player who never comes back cannot keep a game open. Hosting this on a timer is the job
/// of the API; this class only holds the rules.
/// </summary>
public sealed class GameConclusionService(IGameRepository games, IUnitOfWork unitOfWork)
{
    /// <summary>Returns how many games were finished.</summary>
    public async Task<int> FinishExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var finished = 0;
        foreach (var game in await games.GetConcludingGamesWonBeforeAsync(now - Game.ConclusionTimeout, cancellationToken))
        {
            if (game.FinishIfConclusionExpired(now))
                finished++;
        }

        if (finished > 0)
            await unitOfWork.SaveChangesAsync(cancellationToken);

        return finished;
    }
}
