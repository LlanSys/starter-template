using Microsoft.EntityFrameworkCore;
using ST.Application.Features.IAM.ExternalSignIn;
using ST.Persistence.Features.IAM.DataContext;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.Services;

/// <summary>
/// Reads the current workspace's roles that pass <see cref="AutoJoinRoleRules"/>. The role's permissions are read
/// fresh each time, so a role that gains an administrative permission later stops being usable for auto-join.
/// </summary>
internal sealed class AutoJoinRoles(IamDBContext iam)
{
    internal async Task<IReadOnlyList<(string Id, string Name)>> ListEligibleAsync(CancellationToken cancellationToken)
    {
        var roles = await iam.Roles.AsNoTracking().Where(role => !role.IsDeleted)
            .OrderBy(role => role.Name)
            .Select(role => new { role.Id, role.Name, role.TemplateKey })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var permissions = await PermissionsAsync(roles.Select(role => role.Id).ToArray(), cancellationToken).ConfigureAwait(false);

        return roles.Where(role => AutoJoinRoleRules.IsEligible(role.Name, role.TemplateKey,
                permissions.TryGetValue(role.Id, out var keys) ? keys : []))
            .Select(role => (role.Id, role.Name!)).ToArray();
    }

    internal async Task<(string Id, string Name)?> FindEligibleAsync(string? roleId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(roleId))
        {
            return null;
        }

        var role = await iam.Roles.AsNoTracking().Where(item => item.Id == roleId && !item.IsDeleted)
            .Select(item => new { item.Id, item.Name, item.TemplateKey })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        if (role is null)
        {
            return null;
        }

        var permissions = await PermissionsAsync([role.Id], cancellationToken).ConfigureAwait(false);
        return AutoJoinRoleRules.IsEligible(role.Name, role.TemplateKey, permissions.TryGetValue(role.Id, out var keys) ? keys : [])
            ? (role.Id, role.Name!) : null;
    }

    private async Task<Dictionary<string, string[]>> PermissionsAsync(string[] roleIds, CancellationToken cancellationToken)
    {
        var claims = await iam.RoleClaims.AsNoTracking()
            .Where(claim => roleIds.Contains(claim.RoleId) && claim.ClaimType == "permission")
            .Select(claim => new { claim.RoleId, claim.ClaimValue })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return claims.GroupBy(claim => claim.RoleId)
            .ToDictionary(group => group.Key, group => group.Select(claim => claim.ClaimValue ?? string.Empty).ToArray());
    }
}
