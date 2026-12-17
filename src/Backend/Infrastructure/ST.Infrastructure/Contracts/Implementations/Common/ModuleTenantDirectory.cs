using Microsoft.Extensions.Options;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.Domain.Features.ControlPlane.Tenants.Enums;
using ST.Domain.Shared;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Configuration;

namespace ST.Infrastructure.Contracts.Implementations.Common;

/// <summary>The control plane's answer to "which workspaces does this host's workers visit".</summary>
internal sealed class ModuleTenantDirectory(IControlPlaneUnitOfWork plane, IOptions<OrgSettings> options, TimeProvider clock) : IModuleTenantDirectory
{
    private const int MaximumWorkspaces = 10_000;

    public async Task<IReadOnlyList<Guid>> GetActiveTenantsAsync(string moduleKey, CancellationToken cancellationToken)
    {
        // Module keys are stored normalized, so plain equality matches on every provider and can use the index.
        var key = ModuleKeys.Normalize(moduleKey);
        var stamp = options.Value.DeploymentStampId;
        var now = clock.GetUtcNow();

        // An entitlement counts while it is active and has not expired, as in the effective module policy.
        return await plane.Tenants.ListAsync(query => query
            .Where(tenant => tenant.Status == TenantStatus.Active
                && (!stamp.HasValue || tenant.DeploymentStampId == stamp)
                && tenant.Modules.Any(module => module.IsActive && module.ModuleKey == key
                    && (module.ExpiresAt == null || module.ExpiresAt > now)))
            .OrderBy(tenant => tenant.Id)
            .Select(tenant => tenant.Id)
            .Take(MaximumWorkspaces), cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Guid>> GetHostedTenantsAsync(CancellationToken cancellationToken)
    {
        var stamp = options.Value.DeploymentStampId;

        return await plane.Tenants.ListAsync(query => query
            .Where(tenant => tenant.Status == TenantStatus.Active && tenant.WorkspaceVersion > 0
                && (!stamp.HasValue || tenant.DeploymentStampId == stamp))
            .OrderBy(tenant => tenant.Id)
            .Select(tenant => tenant.Id)
            .Take(MaximumWorkspaces), cancellationToken).ConfigureAwait(false);
    }
}
