using Risk.Domain.Events;

namespace Risk.Domain.Common;

/// <summary>
/// An entity that is changed on its own and records what happened to it as domain events. The events
/// are kept in a field, not a property, so EF Core never maps them.
/// </summary>
public abstract class AggregateRoot
{
    private readonly List<IDomainEvent> _domainEvents = [];

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    /// <summary>The events raised since the last call, in order. They are removed from the entity.</summary>
    public IReadOnlyList<IDomainEvent> TakeDomainEvents()
    {
        var events = _domainEvents.ToList();
        _domainEvents.Clear();
        return events;
    }
}
