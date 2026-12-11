namespace ST.Application.Features.ControlPlane.Tenants.Contracts;

/// <summary>Keeps each workspace's setup-owned Tenant Administrator role in step with the modules it can use.</summary>
public interface IWorkspaceAdministratorAccess
{
    /// <summary>
    /// Adds the missing permissions of the workspace's available modules. Does nothing when another deployment stamp
    /// owns the workspace or setup has not created the role yet. Safe to repeat.
    /// </summary>
    Task GrantAvailableAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>Repeats the grant for every initialized workspace this host owns.</summary>
    Task ReconcileAsync(CancellationToken cancellationToken);
}
