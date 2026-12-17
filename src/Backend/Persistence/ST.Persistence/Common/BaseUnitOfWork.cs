using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Shared.Contracts;
using ST.Domain.Shared.Contracts.Common;
using ST.Persistence.Logging;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace ST.Persistence.Common;

public abstract class BaseUnitOfWork<TContext>(
    TContext context,
    IPublisher publisher,
    ILogger logger,
    TimeProvider timeProvider
) where TContext : DbContext
{
    protected TContext Context { get; } = context;
    private readonly IPublisher _publisher = publisher;
    private readonly ILogger _logger = logger;

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(Func<Task<TResult>> operation, CancellationToken cancellationToken)
    {
        var strategy = Context.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            var transaction = await Context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using var configuredTransaction = transaction.ConfigureAwait(false);
            try
            {
                var result = await operation().ConfigureAwait(false);
                await DispatchDomainEventsAsync(cancellationToken).ConfigureAwait(false);
                await Context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return result;
            }
            catch (DbUpdateConcurrencyException ex)
            {
                PersistenceLogDefinitions.LogTransactionConcurrencyRollback(_logger, ex);
                await RollbackAttemptAsync(transaction).ConfigureAwait(false);
                throw;
            }
            catch (Exception ex)
            {
                PersistenceLogDefinitions.LogTransactionErrorRollback(_logger, ex);
                await RollbackAttemptAsync(transaction).ConfigureAwait(false);
                throw;
            }
        }).ConfigureAwait(false);
    }

    private async Task RollbackAttemptAsync(IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            Context.ChangeTracker.Clear();
        }
    }

    public async Task<TResult> ExecuteInTransactionWithRetryAsync<TResult>(
        Func<Task<TResult>> operation,
        int maxRetries = 3,
        int baseDelayMs = 50,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRetries, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(baseDelayMs);
        cancellationToken.ThrowIfCancellationRequested();
        var strategy = Context.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async token =>
        {
            for (var attempt = 1; attempt <= maxRetries; attempt++)
            {
                token.ThrowIfCancellationRequested();

                await using (var transaction = await Context.Database.BeginTransactionAsync(token).ConfigureAwait(false))
                {
                    try
                    {
                        var result = await operation().ConfigureAwait(false);
                        await Context.SaveChangesAsync(token).ConfigureAwait(false);
                        await transaction.CommitAsync(token).ConfigureAwait(false);
                        return result;
                    }
                    catch (DbUpdateConcurrencyException ex) when (attempt < maxRetries)
                    {
                        PersistenceLogDefinitions.LogTransactionConcurrencyRetry(_logger, attempt, maxRetries, ex);
                        await RollbackFailedAttemptAsync(transaction).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        PersistenceLogDefinitions.LogRetryableTransactionErrorRollback(_logger, ex);
                        await RollbackFailedAttemptAsync(transaction).ConfigureAwait(false);
                        throw;
                    }
                }

                // The attempt's transaction and connection are released before the wait, and the wait honours cancellation.
                await Task.Delay(TimeSpan.FromMilliseconds((double)baseDelayMs * attempt), timeProvider, token).ConfigureAwait(false);
            }

            throw new InvalidOperationException("Max retry attempts exceeded due to concurrency conflicts.");
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Discards what the failed attempt tracked and collected, then rolls it back. A rollback that fails too (for example
    /// because the connection is already gone) is logged, so the caller still sees the error that failed the attempt.
    /// </summary>
    private async Task RollbackFailedAttemptAsync(IDbContextTransaction transaction)
    {
        Context.ChangeTracker.Clear();

        if (Context is IDomainEventBuffer buffer)
        {
            buffer.ClearCollectedDomainEvents();
        }

        try
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception rollbackError)
        {
            PersistenceLogDefinitions.LogTransactionRollbackFailed(_logger, rollbackError);
        }
    }

    public bool HasActiveTransaction => Context.Database.CurrentTransaction is not null;

    public async Task<int> CompleteAsync(CancellationToken ct = default)
        => await Context.SaveChangesAsync(ct).ConfigureAwait(false);

    public IReadOnlyList<IDomainEvent> GetPendingDomainEvents()
    {
        var domainEntities = Context.ChangeTracker
            .Entries<IHasDomainEvents>()
            .Where(x => x.Entity.DomainEvents.Any())
            .Select(x => x.Entity)
            .ToList();

        return domainEntities.SelectMany(x => x.DomainEvents).ToList().AsReadOnly();
    }

    public void ClearDomainEvents()
    {
        var domainEntities = Context.ChangeTracker
            .Entries<IHasDomainEvents>()
            .Where(x => x.Entity.DomainEvents.Any())
            .Select(x => x.Entity)
            .ToList();

        domainEntities.ForEach(x => x.ClearDomainEvents());
    }

    private async Task DispatchDomainEventsAsync(CancellationToken cancellationToken)
    {
        var domainEntities = Context.ChangeTracker
            .Entries<IHasDomainEvents>()
            .Where(x => x.Entity.DomainEvents.Any())
            .Select(x => x.Entity)
            .ToList();

        var domainEvents = domainEntities.SelectMany(x => x.DomainEvents).ToList();
        domainEntities.ForEach(x => x.ClearDomainEvents());

        foreach (var domainEvent in domainEvents)
            await _publisher.Publish(domainEvent, cancellationToken).ConfigureAwait(false);
    }
}
