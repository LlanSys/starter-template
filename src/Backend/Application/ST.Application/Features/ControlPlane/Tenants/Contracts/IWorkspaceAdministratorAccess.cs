using ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;

namespace ST.Application.Features.ControlPlane.Tenants.Contracts;

/// <summary>
/// Keeps each workspace's roles in step with the modules it can use: the setup-owned Tenant Administrator role, and
/// roles made from a template that are waiting for optional permissions.
/// </summary>
public interface IWorkspaceAdministratorAccess
{
    /// <summary>
    /// Adds the missing permissions of the workspace's available modules. Does nothing when another deployment stamp
    /// owns the workspace, and skips the administrator role until setup has created it. Only adds. Safe to repeat.
    /// </summary>
    Task GrantAvailableAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>The roles <see cref="GrantAvailableAsync"/> would change if the module were enabled now.</summary>
    Task<ModuleAccessPreviewResponse> PreviewAsync(Guid tenantId, string moduleKey, CancellationToken cancellationToken);

    /// <summary>Repeats the grant for every initialized workspace this host owns.</summary>
    Task ReconcileAsync(CancellationToken cancellationToken);
}
