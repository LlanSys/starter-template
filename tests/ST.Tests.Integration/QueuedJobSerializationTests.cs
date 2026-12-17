using System.Text.Json;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Quartz;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Contracts.Implementations.Common;

namespace ST.Tests.Integration;

/// <summary>
/// A queued request keeps its fields. <see cref="ST.Infrastructure.Jobs.MediatorSerializedJob"/> deserializes the
/// stored data as the stored type, so the stored data must hold the request's own properties.
/// </summary>
public sealed class QueuedJobSerializationTests
{
    [Fact]
    public void Queued_request_keeps_its_fields_tenant_and_actor()
    {
        var tenantId = Guid.CreateVersion7();
        var tenant = Substitute.For<ICurrentTenantProvider>();
        tenant.TenantId.Returns(tenantId);
        var actor = Substitute.For<ICurrentActorProvider>();
        actor.ActorId.Returns("queueing-user");
        var service = new BackgroundJobService(
            Substitute.For<ISchedulerFactory>(), NullLogger<BackgroundJobService>.Instance, tenant, actor);

        var job = service.BuildJob(new SampleCommand("payload", 42));

        var type = Type.GetType(job.JobDataMap.GetString("CommandType")!);
        Assert.Equal(typeof(SampleCommand), type);
        var restored = Assert.IsType<SampleCommand>(JsonSerializer.Deserialize(job.JobDataMap.GetString("CommandData")!, type!));
        Assert.Equal("payload", restored.Text);
        Assert.Equal(42, restored.Number);
        Assert.Equal(tenantId.ToString(), job.JobDataMap.GetString("TenantId"));
        Assert.Equal("queueing-user", job.JobDataMap.GetString("ActorId"));
    }

    public sealed record SampleCommand(string Text, int Number) : IRequest;
}
