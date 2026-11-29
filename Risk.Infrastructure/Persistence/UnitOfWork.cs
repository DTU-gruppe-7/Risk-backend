using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Risk.Application.Exceptions;
using Risk.Application.Interfaces;
using Risk.Domain.Common;
using Risk.Domain.Events;

namespace Risk.Infrastructure.Persistence;

/// <summary>
/// Commits changes, then hands the domain events the saved entities raised to the
/// <see cref="IDomainEventDispatcher"/>. What the events mean (which clients to tell) is decided there,
/// not here. Events are only dispatched once a change is final: after the save, or after the commit
/// inside a transaction.
/// </summary>
public sealed class UnitOfWork(
    AppDbContext context,
    IDomainEventDispatcher dispatcher,
    ILogger<UnitOfWork> logger) : IUnitOfWork
{
    private readonly List<IDomainEvent> _savedEvents = [];
    private bool _inTransaction;

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // Taken before saving: a change that fails to save takes its events with it.
        var events = TakeDomainEvents();
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // Translated here, so Application and the API never depend on EF Core types.
            throw new ConcurrencyConflictException(ex);
        }

        _savedEvents.AddRange(events);

        // Inside a transaction nothing is final until it commits.
        if (!_inTransaction)
            await DispatchAsync(cancellationToken);
    }

    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        _inTransaction = true;
        return new Transaction(this, transaction);
    }

    private List<IDomainEvent> TakeDomainEvents() =>
        context.ChangeTracker.Entries<AggregateRoot>()
            .SelectMany(entry => entry.Entity.TakeDomainEvents())
            .ToList();

    private async Task DispatchAsync(CancellationToken cancellationToken)
    {
        if (_savedEvents.Count == 0)
            return;

        var events = _savedEvents.ToList();
        _savedEvents.Clear();
        try
        {
            await dispatcher.DispatchAsync(events, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The change is already saved. A missed push must not turn into a failed request:
            // clients still get the state on their next fetch or rejoin.
            logger.LogError(exception, "Failed to dispatch {EventCount} domain events of a saved change.", events.Count);
        }
    }

    private sealed class Transaction(UnitOfWork owner, IDbContextTransaction inner) : IUnitOfWorkTransaction
    {
        public async Task CommitAsync(CancellationToken cancellationToken = default)
        {
            await inner.CommitAsync(cancellationToken);
            owner._inTransaction = false;
            await owner.DispatchAsync(cancellationToken);
        }

        // Disposing an uncommitted EF transaction rolls it back, so its events are dropped.
        public async ValueTask DisposeAsync()
        {
            if (owner._inTransaction)
            {
                owner._inTransaction = false;
                owner._savedEvents.Clear();
            }

            await inner.DisposeAsync();
        }
    }
}
