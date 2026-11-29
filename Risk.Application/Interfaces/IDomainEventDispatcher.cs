using Risk.Domain.Events;

namespace Risk.Application.Interfaces;

/// <summary>
/// Reacts to domain events once the change that raised them is saved (committed, inside a transaction).
/// Called by the unit of work, so no use case has to remember to announce what it changed.
/// </summary>
public interface IDomainEventDispatcher
{
    Task DispatchAsync(IReadOnlyList<IDomainEvent> events, CancellationToken cancellationToken = default);
}
