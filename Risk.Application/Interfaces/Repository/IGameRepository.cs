using Risk.Domain.Entities;

namespace Risk.Application.Interfaces.Repository;

public interface IGameRepository : IRepository<Game>
{
    /// <summary>The game with settings and players: everything the aggregate's rules need.</summary>
    Task<Game?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Game?> GetByIdWithDetailsAsync(Guid id, CancellationToken cancellationToken = default);
    /// <summary>Games in any of the given states (all games when empty), newest first.</summary>
    Task<IReadOnlyList<Game>> ListAsync(IReadOnlyCollection<GameState> states, CancellationToken cancellationToken = default);

    /// <summary>
    /// Games the user plays in or hosts, in any of the given states (all when empty).
    /// The most recently ended first, then the newest.
    /// </summary>
    Task<IReadOnlyList<Game>> GetGamesByUserIdAsync(
        Guid userId, IReadOnlyCollection<GameState> states, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Game>> GetInProgressGamesAsync(CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default);
}
