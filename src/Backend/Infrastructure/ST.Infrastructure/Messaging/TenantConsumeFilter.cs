using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Contracts.Implementations.Common;

namespace ST.Infrastructure.Messaging;

/// <summary>
/// Runs a consumer as the workspace named in the message. A message that names no workspace
/// (<see cref="ITenantIntegrationEvent"/> not implemented) runs as the host's default workspace, as before.
/// An empty workspace id faults the message: it is retried and then dead-lettered, never run against other data.
/// </summary>
public sealed class TenantConsumeFilter<TMessage>(BackgroundExecutionContext executionContext) : IFilter<ConsumeContext<TMessage>>
    where TMessage : class
{
    public Task Send(ConsumeContext<TMessage> context, IPipe<ConsumeContext<TMessage>> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (context.Message is ITenantIntegrationEvent tenantEvent)
        {
            executionContext.Initialize(tenantEvent.TenantId, ICurrentActorProvider.SystemActor);
        }

        return next.Send(context);
    }

    public void Probe(ProbeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.CreateFilterScope("tenant");
    }
}
