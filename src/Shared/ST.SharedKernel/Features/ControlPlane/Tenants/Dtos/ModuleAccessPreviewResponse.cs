namespace ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;

/// <summary>
/// The roles that gain permissions when a module is enabled for a workspace. <paramref name="CanListRoles"/> is false
/// when this host does not serve the workspace, so its roles cannot be read here.
/// </summary>
public sealed record ModuleAccessPreviewResponse(bool CanListRoles, IReadOnlyList<ModuleRoleGainResponse> Roles);
