using Microsoft.EntityFrameworkCore;
using Risk.Application.Interfaces.Repository;
using Risk.Domain.Entities;
using Risk.Infrastructure.Persistence;

namespace Risk.Infrastructure.Repositories;

public class GameRepository(AppDbContext context) : Repository<Game>(context), IGameRepository
{
    // Players include their user, so game responses can show player names.
    private IQueryable<Game> WithSettingsAndPlayers =>
        _dbSet.Include(g => g.Settings).Include(g => g.Players).ThenInclude(p => p.User);

    public Task<Game?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        WithSettingsAndPlayers.FirstOrDefaultAsync(g => g.Id == id, cancellationToken);

    public async Task<Game?> GetByIdWithDetailsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _dbSet
            .Include(g => g.Settings)
            .Include(g => g.Players)
            .ThenInclude(p => p.User)
            .Include(g => g.Territories)
            .ThenInclude(t => t.Owner)
            .AsSplitQuery()
            .FirstOrDefaultAsync(g => g.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<Game>> ListAsync(
        IReadOnlyCollection<GameState> states, CancellationToken cancellationToken = default) =>
        await InStates(WithSettingsAndPlayers.AsNoTracking(), states)
            .OrderByDescending(g => g.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Game>> GetGamesByUserIdAsync(
        Guid userId, IReadOnlyCollection<GameState> states, CancellationToken cancellationToken = default) =>
        await InStates(WithSettingsAndPlayers.AsNoTracking(), states)
            .Where(g => g.Players.Any(p => p.UserId == userId) || g.HostId == userId)
            .OrderByDescending(g => g.EndedAt)
            .ThenByDescending(g => g.CreatedAt)
            .ToListAsync(cancellationToken);

    private static IQueryable<Game> InStates(IQueryable<Game> query, IReadOnlyCollection<GameState> states) =>
        states.Count == 0 ? query : query.Where(g => states.Contains(g.State));

    public async Task<IReadOnlyList<Game>> GetInProgressGamesAsync(CancellationToken cancellationToken = default) =>
        await _dbSet
            .Include(g => g.Settings)
            .Include(g => g.Players)
            .Include(g => g.Territories)
            .AsSplitQuery()
            .Where(g => g.State == GameState.InProgress && g.Settings != null && g.Settings.TurnTimeLimit > 0)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Game>> GetConcludingGamesWonBeforeAsync(
        DateTimeOffset wonBefore, CancellationToken cancellationToken = default) =>
        await WithSettingsAndPlayers
            .Where(g => g.State == GameState.Concluding && g.EndedAt <= wonBefore)
            .ToListAsync(cancellationToken);
}
