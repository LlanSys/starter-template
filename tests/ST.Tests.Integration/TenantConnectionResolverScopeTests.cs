using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using ST.Application.Contracts.Interfaces.Common;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.Domain.Features.ControlPlane.Tenants.Contracts.Repositories;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Domain.Features.ControlPlane.Tenants.Enums;
using ST.Domain.Shared.Contracts.Common;
using ST.Domain.Shared.Exceptions;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Contracts.Implementations.Common;
using ST.Persistence.Common.Configuration;

namespace ST.Tests.Integration;

/// <summary>
/// EF asks the resolver at every connection open, so a scope remembers a workspace it has already checked. A refusal is
/// never remembered: a workspace that is suspended, moved or bound to another stamp stays refused, and the next request
/// looks again.
/// </summary>
public sealed class TenantConnectionResolverScopeTests
{
    private static readonly Guid TenantId = Guid.Parse("0194f700-0000-7000-8000-0000000000b1");
    private static readonly Guid StampId = Guid.Parse("0194f700-0000-7000-8000-0000000000b2");

    [Fact]
    public async Task A_scope_looks_up_an_active_workspace_once()
    {
        var world = new World(TenantStatus.Active);
        var resolver = world.NewScopeResolver();

        var first = await resolver.GetConnectionStringAsync();
        var second = await resolver.GetConnectionStringAsync();
        var provider = await resolver.GetDatabaseProviderAsync();

        Assert.Equal("Server=workspace;Database=ws;", first);
        Assert.Equal(first, second);
        Assert.Null(provider);
        await world.Tenants.Received(1).FindByIdAsync(TenantId, Arg.Any<CancellationToken>());
        await world.Stamps.DidNotReceiveWithAnyArgs().FindByIdAsync(default, default);
    }

    [Fact]
    public async Task A_suspended_workspace_is_refused_every_time_and_looked_up_again()
    {
        var world = new World(TenantStatus.Suspended);
        var resolver = world.NewScopeResolver();

        await Assert.ThrowsAsync<TenantNotResolvedException>(() => resolver.GetConnectionStringAsync());
        await Assert.ThrowsAsync<TenantNotResolvedException>(() => resolver.GetDatabaseProviderAsync());

        await world.Tenants.Received(2).FindByIdAsync(TenantId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_refusal_does_not_stick_when_the_workspace_becomes_active()
    {
        var world = new World(TenantStatus.Suspended);
        var resolver = world.NewScopeResolver();
        await Assert.ThrowsAsync<TenantNotResolvedException>(() => resolver.GetConnectionStringAsync());

        world.Tenant.Status = TenantStatus.Active;

        Assert.Equal("Server=workspace;Database=ws;", await resolver.GetConnectionStringAsync());
    }

    [Fact]
    public async Task A_workspace_bound_to_another_stamp_is_refused()
    {
        var world = new World(TenantStatus.Active, boundStamp: Guid.Parse("0194f700-0000-7000-8000-0000000000b9"));
        var resolver = world.NewScopeResolver();

        await Assert.ThrowsAsync<TenantNotResolvedException>(() => resolver.GetConnectionStringAsync());
    }

    [Fact]
    public async Task Each_scope_looks_up_the_workspace_itself()
    {
        var world = new World(TenantStatus.Active);

        _ = await world.NewScopeResolver().GetConnectionStringAsync();
        _ = await world.NewScopeResolver().GetConnectionStringAsync();

        await world.Tenants.Received(2).FindByIdAsync(TenantId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Without_a_resolved_workspace_nothing_is_looked_up()
    {
        var world = new World(TenantStatus.Active);
        var resolver = world.NewScopeResolver(tenantResolved: false);

        Assert.Null(await resolver.GetConnectionStringAsync());
        await world.Tenants.DidNotReceiveWithAnyArgs().FindByIdAsync(default, default);
    }

    private sealed class World
    {
        private readonly IServiceProvider _services;
        private readonly Guid? _boundStamp;

        public World(TenantStatus status, Guid? boundStamp = null)
        {
            _boundStamp = boundStamp;
            Tenant = new Tenant
            {
                Id = TenantId,
                DeploymentStampId = StampId,
                Identifier = "ws",
                DisplayName = "Workspace",
                HostName = "ws.example.test",
                Status = status,
                CreatedBy = "TenantConnectionResolverScopeTests",
                DeploymentStamp = new DeploymentStamp
                {
                    Id = StampId,
                    Name = "Stamp",
                    TargetResourceGroup = "rg",
                    IsolationTier = IsolationTier.Pooled,
                    DatabaseConnectionString = "encrypted",
                    CreatedBy = "TenantConnectionResolverScopeTests"
                }
            };
            Tenants.FindByIdAsync(TenantId, Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<Tenant?>(Tenant));
            var unit = Substitute.For<IControlPlaneUnitOfWork>();
            unit.Tenants.Returns(Tenants);
            unit.DeploymentStamps.Returns(Stamps);
            _services = new ServiceCollection().AddScoped(_ => unit).BuildServiceProvider();
        }

        public Tenant Tenant { get; }

        public ITenantRepository Tenants { get; } = Substitute.For<ITenantRepository>();

        public IDeploymentStampRepository Stamps { get; } = Substitute.For<IDeploymentStampRepository>();

        public TenantConnectionResolver NewScopeResolver(bool tenantResolved = true)
        {
            var tenant = Substitute.For<ICurrentTenantProvider>();
            if (tenantResolved)
            {
                tenant.TenantId.Returns(TenantId);
            }
            else
            {
                tenant.TenantId.Returns(_ => throw new TenantNotResolvedException("none"));
            }

            var encryption = Substitute.For<IEncryptionService>();
            encryption.Decrypt("encrypted").Returns("Server=workspace;Database=ws;");

            return new TenantConnectionResolver(
                tenant,
                _services.GetRequiredService<IServiceScopeFactory>(),
                encryption,
                Options.Create(new DatabaseSettings()),
                Options.Create(new OrgSettings { DeploymentStampId = _boundStamp }));
        }
    }
}
