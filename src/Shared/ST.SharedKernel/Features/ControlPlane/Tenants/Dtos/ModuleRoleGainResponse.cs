namespace ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;

/// <summary>A workspace role and the names of the permissions it gains when a module is enabled.</summary>
public sealed record ModuleRoleGainResponse(string RoleName, IReadOnlyList<string> Permissions);
