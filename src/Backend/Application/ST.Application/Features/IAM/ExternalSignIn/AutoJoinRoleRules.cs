using ST.Application.Features.IAM.Users;

namespace ST.Application.Features.IAM.ExternalSignIn;

/// <summary>
/// Which roles may be given to accounts created automatically on first sign-in. They must be low-privilege: no
/// administrator role and no permission that manages people, roles, sign-in, workspace settings or the platform.
/// </summary>
public static class AutoJoinRoleRules
{
    /// <summary>The template key of the provisioning-owned Tenant Administrator role.</summary>
    public const string AdministratorTemplateKey = "iam-administrator";

    private static readonly string[] AdministrativeFamilies = ["users.", "roles.", "sign_in.", "tenant-settings.", "control_plane."];

    public static bool IsAdministrativePermission(string permission)
    {
        ArgumentNullException.ThrowIfNull(permission);
        var key = permission.Trim();

        return AdministrativeFamilies.Any(family => key.StartsWith(family, StringComparison.OrdinalIgnoreCase))
            || key.EndsWith(".admin", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsEligible(string? roleName, string? templateKey, IEnumerable<string> permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        return !string.IsNullOrWhiteSpace(roleName)
            && !RoleAccessRules.IsProtectedRole(roleName)
            && !string.Equals(templateKey, AdministratorTemplateKey, StringComparison.OrdinalIgnoreCase)
            && !permissions.Any(IsAdministrativePermission);
    }
}
