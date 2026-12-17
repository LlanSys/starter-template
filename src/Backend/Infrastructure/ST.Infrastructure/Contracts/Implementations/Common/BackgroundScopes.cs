using Microsoft.Extensions.DependencyInjection;
using ST.Domain.Shared.Contracts.Common;

namespace ST.Infrastructure.Contracts.Implementations.Common;

/// <summary>Opens service scopes that run as one workspace, for workers that visit each workspace in turn.</summary>
internal static class BackgroundScopes
{
    /// <summary>A scope whose tenant and audit actor are the given workspace and the system actor.</summary>
    public static AsyncServiceScope CreateTenantScope(this IServiceScopeFactory scopes, Guid tenantId)
    {
        ArgumentNullException.ThrowIfNull(scopes);

        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<BackgroundExecutionContext>()
            .Initialize(tenantId, ICurrentActorProvider.SystemActor);
        return scope;
    }
}
