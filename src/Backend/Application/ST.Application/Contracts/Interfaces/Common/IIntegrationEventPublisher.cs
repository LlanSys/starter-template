using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Shared.Contracts;
using ST.Domain.Shared.Contracts.Common;

namespace ST.Application.Contracts.Interfaces.Common;

public interface IIntegrationEventPublisher
{
    /// <summary>False when messaging is switched off and staged events go nowhere.</summary>
    bool IsDurable { get; }

    Task PublishAsync<TIntegrationEvent>(TIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
        where TIntegrationEvent : IIntegrationEvent;
}
