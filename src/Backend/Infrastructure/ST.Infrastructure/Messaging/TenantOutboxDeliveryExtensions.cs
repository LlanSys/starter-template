using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Contracts.Implementations.Common;

namespace ST.Infrastructure.Messaging;

public static class TenantOutboxDeliveryExtensions
{
    /// <summary>
    /// Routes each MassTransit EF outbox delivery worker (one hosted <c>BusOutboxDeliveryService&lt;TDbContext&gt;</c>
    /// per context) through scopes that run as one workspace in turn, so a workspace with its own database has its
    /// outbox delivered and every delivery query runs under a resolved workspace like any other background work.
    /// Call it after the outbox is registered.
    /// </summary>
    public static IServiceCollection RouteEntityFrameworkOutboxDeliveryByTenant(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<TenantOutboxRouting>();
        services.AddHostedService(provider => provider.GetRequiredService<TenantOutboxRouting>());

        var routed = 0;
        for (var i = 0; i < services.Count; i++)
        {
            var descriptor = services[i];
            if (descriptor.ServiceType != typeof(IHostedService) || !IsOutboxDeliveryService(descriptor.ImplementationType))
            {
                continue;
            }

            var implementationType = descriptor.ImplementationType!;
            services[i] = ServiceDescriptor.Describe(
                typeof(IHostedService),
                provider => (IHostedService)ActivatorUtilities.CreateInstance(
                    new RoutedProvider(provider, provider.GetRequiredService<TenantOutboxRouting>()), implementationType),
                descriptor.Lifetime);
            routed++;
        }

        if (routed == 0)
        {
            // Fail at startup rather than silently delivering without workspace scopes.
            throw new InvalidOperationException(
                "No MassTransit EF outbox delivery services were registered before tenant routing was applied.");
        }

        return services;
    }

    private static bool IsOutboxDeliveryService(Type? type)
    {
        return type is { IsGenericType: true }
            && type.GetGenericTypeDefinition().Name.StartsWith("BusOutboxDeliveryService", StringComparison.Ordinal)
            && type.Namespace?.StartsWith("MassTransit", StringComparison.Ordinal) == true;
    }

    /// <summary>Hands the delivery service a scope factory whose scopes each run as the next workspace.</summary>
    internal sealed class RoutedProvider(IServiceProvider inner, TenantOutboxRouting routing)
        : IServiceProvider, IServiceScopeFactory
    {
        private int _cursor = -1;

        public object? GetService(Type serviceType)
        {
            // ActivatorUtilities injects IServiceProvider into the delivery service.
            return serviceType == typeof(IServiceScopeFactory) || serviceType == typeof(IServiceProvider)
                ? this
                : inner.GetService(serviceType);
        }

        public IServiceScope CreateScope()
        {
            var scope = inner.CreateScope();
            var tenantId = routing.NextTenant(ref _cursor);
            if (tenantId.HasValue)
            {
                scope.ServiceProvider.GetRequiredService<BackgroundExecutionContext>()
                    .Initialize(tenantId.Value, ICurrentActorProvider.SystemActor);
            }

            return scope;
        }
    }
}
