using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Quartz;
using System.Linq.Expressions;
using System.Security.Claims;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.Domain.Features.ControlPlane.Tenants.Contracts.Repositories;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Domain.Features.ControlPlane.Tenants.Enums;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Contracts.Implementations.Common;
using ST.Infrastructure.Jobs;
using System.Text.Json;

namespace ST.Tests.Unit.Jobs;

/// <summary>Background work runs in the workspace and as the actor that queued it, and never in another workspace.</summary>
public sealed class BackgroundExecutionTests
{
    [Fact]
    public void AnExecutionContextIsSetOnceAndNeedsAWorkspaceAndAnActor()
    {
        var context = new BackgroundExecutionContext();

        Assert.Throws<ArgumentException>(() => context.Initialize(Guid.Empty, "actor"));
        Assert.Throws<ArgumentException>(() => context.Initialize(Guid.CreateVersion7(), " "));
        Assert.Null(context.TenantId);

        var tenant = Guid.CreateVersion7();
        context.Initialize(tenant, "actor");

        Assert.Equal(tenant, context.TenantId);
        Assert.Equal("actor", context.ActorId);
        Assert.Throws<InvalidOperationException>(() => context.Initialize(Guid.CreateVersion7(), "other"));
        Assert.Equal(tenant, context.TenantId);
    }

    [Fact]
    public void TheProvidersPreferTheBackgroundContextOverTheRequestAndTheHostDefault()
    {
        var jobTenant = Guid.CreateVersion7();
        var hostTenant = Guid.CreateVersion7();
        var requestTenant = Guid.CreateVersion7();
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("tenant_id", requestTenant.ToString()), new Claim(ClaimTypes.NameIdentifier, "request-user")], "test"))
        };
        var accessor = new HttpContextAccessor { HttpContext = http };
        var settings = Options.Create(new OrgSettings { DefaultTenantId = hostTenant });
        var background = new BackgroundExecutionContext();

        var tenants = new CurrentTenantProvider(accessor, settings, null, background);
        var actors = new CurrentActorProvider(accessor, background);
        Assert.Equal(requestTenant, tenants.TenantId);
        Assert.Equal("request-user", actors.ActorId);

        background.Initialize(jobTenant, "queueing-user");

        Assert.Equal(jobTenant, tenants.TenantId);
        Assert.Equal("queueing-user", actors.ActorId);
    }

    [Fact]
    public void WithoutARequestOrBackgroundContextTheActorIsTheSystemActor()
    {
        var actors = new CurrentActorProvider(new HttpContextAccessor());

        Assert.Equal(ICurrentActorProvider.SystemActor, actors.ActorId);
    }

    [Fact]
    public async Task TwoQueuedJobsEachRunInTheirOwnWorkspaceAndActorNeverTheOthers()
    {
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        var seen = new List<(Guid Tenant, string Actor)>();
        var sender = Substitute.For<ISender>();
        var services = new ServiceCollection();
        services.AddSingleton(PlaneFor(first, second));
        services.AddScoped<BackgroundExecutionContext>();
        services.AddScoped<ICurrentTenantProvider>(provider => new CurrentTenantProvider(
            new HttpContextAccessor(), Options.Create(new OrgSettings { DefaultTenantId = Guid.CreateVersion7() }), null,
            provider.GetRequiredService<BackgroundExecutionContext>()));
        services.AddScoped<ICurrentActorProvider>(provider => new CurrentActorProvider(
            new HttpContextAccessor(), provider.GetRequiredService<BackgroundExecutionContext>()));
        services.AddScoped<ISender>(provider =>
        {
            var tenant = provider.GetRequiredService<ICurrentTenantProvider>();
            var actor = provider.GetRequiredService<ICurrentActorProvider>();
            sender.Send(Arg.Any<IRequest>(), Arg.Any<CancellationToken>()).Returns(_ =>
            {
                seen.Add((tenant.TenantId, actor.ActorId));
                return Task.CompletedTask;
            });
            return sender;
        });
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var job = new MediatorSerializedJob(provider, new BackgroundJobSettings());

        await job.Execute(Context(first, "user-one"), default);
        await job.Execute(Context(second, "user-two"), default);

        Assert.Equal([(first, "user-one"), (second, "user-two")], seen);
    }

    [Fact]
    public async Task AJobQueuedBeforeActorsWereRecordedRunsAsTheSystemActor()
    {
        var tenantId = Guid.CreateVersion7();
        var execution = new BackgroundExecutionContext();
        var services = new ServiceCollection();
        services.AddSingleton(PlaneFor(tenantId));
        services.AddScoped(_ => execution);
        services.AddScoped(_ => Substitute.For<ISender>());
        await using var provider = services.BuildServiceProvider();
        var job = new MediatorSerializedJob(provider, new BackgroundJobSettings());

        await job.Execute(Context(tenantId, actor: null), default);

        Assert.Equal(ICurrentActorProvider.SystemActor, execution.ActorId);
    }

    [Fact]
    public async Task AJobForAWorkspaceThatIsNotActiveDoesNotRun()
    {
        var sender = Substitute.For<ISender>();
        var services = new ServiceCollection();
        services.AddSingleton(PlaneFor());
        services.AddScoped<BackgroundExecutionContext>();
        services.AddScoped(_ => sender);
        await using var provider = services.BuildServiceProvider();
        var job = new MediatorSerializedJob(provider, new BackgroundJobSettings());

        await Assert.ThrowsAsync<JobExecutionException>(() => job.Execute(Context(Guid.CreateVersion7(), "user"), default).AsTask());

        await sender.DidNotReceiveWithAnyArgs().Send(default(IRequest)!, default);
    }

    private static IJobExecutionContext Context(Guid tenant, string? actor)
    {
        var map = new JobDataMap
        {
            [MediatorSerializedJob.TenantIdKey] = tenant.ToString(),
            [MediatorSerializedJob.CommandDataKey] = JsonSerializer.Serialize(new Command { Value = "x" }),
            [MediatorSerializedJob.CommandTypeKey] = typeof(Command).AssemblyQualifiedName!
        };
        if (actor is not null)
        {
            map[MediatorSerializedJob.ActorIdKey] = actor;
        }

        var context = Substitute.For<IJobExecutionContext>();
        context.MergedJobDataMap.Returns(map);
        return context;
    }

    /// <summary>A control plane in which only the given workspaces are active.</summary>
    private static IControlPlaneUnitOfWork PlaneFor(params Guid[] active)
    {
        var plane = Substitute.For<IControlPlaneUnitOfWork>();
        var tenants = Substitute.For<ITenantRepository>();
        plane.Tenants.Returns(tenants);
        tenants.AnyAsync(Arg.Any<Expression<Func<Tenant, bool>>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var predicate = call.Arg<Expression<Func<Tenant, bool>>>().Compile();
            return Task.FromResult(active.Any(id => predicate(new Tenant
            {
                Id = id,
                Identifier = "probe",
                DisplayName = "probe",
                HostName = "probe.invalid",
                CreatedBy = "test",
                Status = TenantStatus.Active
            })));
        });
        return plane;
    }

    private sealed class Command : IRequest
    {
        public string Value { get; init; } = string.Empty;
    }
}
