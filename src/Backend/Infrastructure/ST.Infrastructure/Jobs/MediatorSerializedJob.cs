using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.Domain.Features.ControlPlane.Tenants.Enums;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Contracts.Implementations.Common;
using System;
using System.Text.Json;

namespace ST.Infrastructure.Jobs;

/// <summary>
/// Runs a queued command in the workspace and as the actor that queued it. The workspace is checked against the
/// control plane first, so a job for a workspace that has since been suspended or removed fails instead of running.
/// </summary>
// DisallowConcurrentExecution prevents the same specific job from running twice at once
[DisallowConcurrentExecution]
public class MediatorSerializedJob(IServiceProvider _serviceProvider, BackgroundJobSettings settings) : IJob
{
    public const string CommandDataKey = "CommandData";
    public const string CommandTypeKey = "CommandType";
    public const string TenantIdKey = "TenantId";
    public const string ActorIdKey = "ActorId";

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        // Get the serialized data from the job map
        var data = context.MergedJobDataMap.GetString(CommandDataKey);
        var typeName = context.MergedJobDataMap.GetString(CommandTypeKey);

        if (string.IsNullOrWhiteSpace(data) || string.IsNullOrWhiteSpace(typeName)) return;

        // Reconstruct the Type
        var type = Type.GetType(typeName);
        if (type == null)
        {
            return;
        }

        // Deserialize back to the original Request object
        if (JsonSerializer.Deserialize(data, type) is IRequest request)
        {
            // Explicitly creating a scope ensures that the UnitOfWork and DBContext
            // used by the handler are fresh and disposed correctly.
            await using var scope = _serviceProvider.CreateAsyncScope();
            var serializedTenant = context.MergedJobDataMap.GetString(TenantIdKey);
            var tenantId = serializedTenant is null ? settings.LegacyTenantId
                : Guid.TryParse(serializedTenant, out var parsed) ? parsed : Guid.Empty;
            if (tenantId == Guid.Empty)
            {
                throw new JobExecutionException("The queued operation has no verified workspace assignment.");
            }

            var plane = scope.ServiceProvider.GetRequiredService<IControlPlaneUnitOfWork>();
            if (!await plane.Tenants.AnyAsync(tenant => tenant.Id == tenantId && tenant.Status == TenantStatus.Active, cancellationToken).ConfigureAwait(false))
            {
                throw new JobExecutionException("The queued workspace is unavailable.");
            }

            // Jobs queued before the actor was recorded are still waiting in the Quartz store: they keep running
            // as the system actor, as they always did.
            var actorId = context.MergedJobDataMap.GetString(ActorIdKey);
            if (string.IsNullOrWhiteSpace(actorId))
            {
                actorId = ICurrentActorProvider.SystemActor;
            }

            scope.ServiceProvider.GetRequiredService<BackgroundExecutionContext>().Initialize(tenantId, actorId);
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();

            // Send it back through MediatR (This triggers EmailHandler, etc.)
            await sender.Send(request, cancellationToken).ConfigureAwait(false);
        }
    }

}
