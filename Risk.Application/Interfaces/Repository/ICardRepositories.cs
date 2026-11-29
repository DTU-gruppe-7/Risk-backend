using Risk.Domain.Entities;

namespace Risk.Application.Interfaces.Repository;

public interface IBonusCardRepository
{
    void Add(BonusCard card);
    Task<BonusCard?> GetNextUnassignedAsync(Guid gameId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BonusCard>> GetByPlayerIdAsync(Guid gameId, Guid playerId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BonusCard>> GetByGameIdAsync(Guid gameId, Guid? playerId = null, CancellationToken cancellationToken = default);
}

public interface IMissionCardRepository
{
    void Add(MissionCard card);
    Task<MissionCard?> GetAsync(Guid gameId, Guid cardId, CancellationToken cancellationToken = default);
    Task<MissionCard?> GetByPlayerIdAsync(Guid gameId, Guid playerId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<MissionCard>> GetByGameIdAsync(Guid gameId, Guid? playerId = null, CancellationToken cancellationToken = default);
}
