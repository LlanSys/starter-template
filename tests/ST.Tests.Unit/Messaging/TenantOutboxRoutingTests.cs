using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Contracts.Implementations.Common;
using ST.Infrastructure.Messaging;
using ST.Persistence.Features.Shared.DataContext;

namespace ST.Tests.Unit.Messaging;

/// <summary>Outbox delivery visits the host and then each hosted workspace in turn, each as that workspace.</summary>
public sealed class TenantOutboxRoutingTests
{
    [Fact]
    public void DeliveryRoundRobinsFromTheHostThroughEveryWorkspace()
    {
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        using var services = new ServiceCollection().BuildServiceProvider();
        using var routing = new TenantOutboxRouting(services.GetRequiredService<IServiceScopeFactory>(), null!);
        var cursor = -1;

        Assert.Null(routing.NextTenant(ref cursor));
        Assert.Null(routing.NextTenant(ref cursor));

        routing.SetTenants([first, second]);
        cursor = -1;
        var visited = Enumerable.Range(0, 6).Select(_ => routing.NextTenant(ref cursor)).ToArray();

        Assert.Equal([null, first, second, null, first, second], visited);

        routing.SetTenants([]);
        cursor = -1;
        Assert.Null(routing.NextTenant(ref cursor));
        Assert.Null(routing.NextTenant(ref cursor));
    }

    [Fact]
    public void EachDeliveryScopeRunsAsTheNextWorkspaceAndTheHostScopeRunsAsNoneOfThem()
    {
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        using var services = new ServiceCollection().AddScoped<BackgroundExecutionContext>().BuildServiceProvider();
        using var routing = new TenantOutboxRouting(services.GetRequiredService<IServiceScopeFactory>(), null!);
        routing.SetTenants([first, second]);
        var routed = new TenantOutboxDeliveryExtensions.RoutedProvider(services, routing);

        var seen = Enumerable.Range(0, 4).Select(_ =>
        {
            using var scope = routed.CreateScope();
            return scope.ServiceProvider.GetRequiredService<BackgroundExecutionContext>().TenantId;
        }).ToArray();

        Assert.Equal([null, first, second, null], seen);
        Assert.Same(routed, routed.GetService(typeof(IServiceScopeFactory)));
        Assert.Same(routed, routed.GetService(typeof(IServiceProvider)));
    }

    [Fact]
    public void RoutingReplacesEveryOutboxDeliveryWorkerAndFailsWhenThereIsNone()
    {
        var services = new ServiceCollection();
        services.AddMassTransit(registration =>
        {
            registration.AddEntityFrameworkOutbox<SharedDBContext>(outbox =>
            {
                outbox.UseSqlite();
                outbox.UseBusOutbox();
            });
        });
        var before = services.Count(IsOutboxDelivery);
        Assert.True(before >= 1);

        services.RouteEntityFrameworkOutboxDeliveryByTenant();

        Assert.Equal(0, services.Count(IsOutboxDelivery));
        Assert.Contains(services, d => d.ServiceType == typeof(TenantOutboxRouting));

        var empty = new ServiceCollection();
        Assert.Throws<InvalidOperationException>(() => empty.RouteEntityFrameworkOutboxDeliveryByTenant());
    }

    private static bool IsOutboxDelivery(ServiceDescriptor descriptor)
    {
        return descriptor.ServiceType == typeof(IHostedService)
            && descriptor.ImplementationType is { IsGenericType: true } type
            && type.GetGenericTypeDefinition().Name.StartsWith("BusOutboxDeliveryService", StringComparison.Ordinal);
    }
}
