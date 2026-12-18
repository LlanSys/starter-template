using ST.Domain.Shared.Contracts.Common;

namespace ST.Persistence.Common;

/// <summary>
/// The domain events a context collected while saving. A unit of work empties the buffer when it discards an attempt, so
/// events of a rolled-back save are never published later.
/// </summary>
public interface IDomainEventBuffer
{
    IReadOnlyList<IDomainEvent>? GetCollectedDomainEvents();

    void ClearCollectedDomainEvents();
}
