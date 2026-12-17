using ST.Application.Contracts.Interfaces.Common;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Jobs;
using ST.Infrastructure.Logging;
using MediatR;
using Microsoft.Extensions.Logging;
using Quartz;
using System.Text.Json;
using TriggerBuilder = Quartz.TriggerBuilder;

namespace ST.Infrastructure.Contracts.Implementations.Common;

internal sealed class BackgroundJobService(ISchedulerFactory _schedulerFactory, ILogger<BackgroundJobService> logger, ICurrentTenantProvider tenant, ICurrentActorProvider actor) : IBackgroundJobService
{
    public void Enqueue(IRequest request)
    {
        try
        {
            var job = BuildJob(request);

            var trigger = TriggerBuilder.Create()
                .StartNow()
                .Build();

            // Fire and forget: schedule it on the Quartz scheduler
            _ = Task.Run(async () =>
            {
                var scheduler = await _schedulerFactory.GetScheduler().ConfigureAwait(false);
                await scheduler.ScheduleJob(job, trigger).ConfigureAwait(false);
            });
        }
        catch (Exception ex)
        {
            ServiceLogDefinitions.LogBackgroundJobEnqueueError(logger, request.GetType().Name, ex);
            throw;
        }
    }

    public async Task EnqueueAsync(IRequest? request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var scheduler = await _schedulerFactory.GetScheduler(ct).ConfigureAwait(false);

        // Define the Job
        var job = BuildJob(request);

        // Define the Trigger (Execute now)
        var trigger = TriggerBuilder.Create()
            .StartNow()
            .Build();

        // Schedule the job
        await scheduler.ScheduleJob(job, trigger, cancellationToken: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Builds the Quartz job for a request. The request is serialized as its runtime type: serializing it through
    /// the <see cref="IRequest"/> interface wrote no properties, so every queued command ran with empty fields.
    /// </summary>
    internal IJobDetail BuildJob(IRequest request)
    {
        var type = request.GetType();

        return JobBuilder.Create<MediatorSerializedJob>()
            .WithIdentity($"{type.Name}_{Guid.CreateVersion7()}", "MediatRGroup")
            .UsingJobData(MediatorSerializedJob.CommandDataKey, JsonSerializer.Serialize(request, type))
            .UsingJobData(MediatorSerializedJob.CommandTypeKey, type.AssemblyQualifiedName!)
            .UsingJobData(MediatorSerializedJob.TenantIdKey, tenant.TenantId.ToString())
            .UsingJobData(MediatorSerializedJob.ActorIdKey, actor.ActorId)
            .Build();
    }
}
