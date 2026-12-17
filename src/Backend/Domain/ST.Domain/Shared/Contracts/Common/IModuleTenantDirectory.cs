namespace ST.Domain.Shared.Contracts.Common;

/// <summary>
/// Lists the workspaces a per-workspace background worker should visit. Only workspaces on this host's
/// deployment stamp are returned. The worker opens one tenant scope per workspace and keeps going when one fails.
/// </summary>
public interface IModuleTenantDirectory
{
    /// <summary>
    /// Active workspaces on this stamp with an active entitlement to the module. The key is normalized, so any
    /// casing or surrounding spaces match.
    /// </summary>
    Task<IReadOnlyList<Guid>> GetActiveTenantsAsync(string moduleKey, CancellationToken cancellationToken);

    /// <summary>Active, set-up workspaces on this stamp, whatever their modules, for platform-wide sweeps.</summary>
    Task<IReadOnlyList<Guid>> GetHostedTenantsAsync(CancellationToken cancellationToken);
}
