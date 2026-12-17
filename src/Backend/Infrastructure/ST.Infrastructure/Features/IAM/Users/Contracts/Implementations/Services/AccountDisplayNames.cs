using Microsoft.EntityFrameworkCore;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Persistence.Features.IAM.DataContext;
using ST.SharedKernel.Features.ControlPlane;

namespace ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;

internal sealed class AccountDisplayNames(IamDBContext iam, ICurrentTenantProvider tenant) : IAccountDisplayNames
{
    public async Task<IReadOnlyDictionary<string, string>> FindAsync(IEnumerable<string> actorIds, CancellationToken cancellationToken)
    {
        var names = actorIds.Where(id => !string.IsNullOrEmpty(id)).Distinct(StringComparer.Ordinal).ToDictionary(id => id,
            id => string.Equals(id, ICurrentActorProvider.SystemActor, StringComparison.Ordinal)
                ? ICurrentActorProvider.SystemActor : IAccountDisplayNames.UnknownUser, StringComparer.Ordinal);

        var ids = names.Keys.Where(id => !string.Equals(id, ICurrentActorProvider.SystemActor, StringComparison.Ordinal)).ToArray();

        if (ids.Length == 0)
        {
            return names;
        }

        // Deleted accounts still name the work they did, so query filters are off and the workspace is matched explicitly.
        var owner = tenant.TenantId;
        var accounts = await iam.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(user => user.TenantId == owner && ids.Contains(user.Id))
            .Select(user => new { user.Id, user.FirstName, user.LastName }).ToListAsync(cancellationToken).ConfigureAwait(false);

        foreach (var account in accounts)
        {
            var name = $"{account.FirstName} {account.LastName}".Trim();

            if (name.Length > 0)
            {
                names[account.Id] = name;
            }
        }

        var unresolved = ids.Where(id => string.Equals(names[id], IAccountDisplayNames.UnknownUser, StringComparison.Ordinal)).ToArray();

        // Platform support staff act inside customer workspaces through support grants, so their accounts belong to the platform
        // workspace. Say who they are, never their names; inside the platform workspace they are ordinary accounts above.
        if (unresolved.Length > 0 && owner != Tenant.PlatformTenantId)
        {
            var staff = await iam.Users.IgnoreQueryFilters().AsNoTracking()
                .Where(user => user.TenantId == Tenant.PlatformTenantId && unresolved.Contains(user.Id)
                    && iam.UserClaims.Any(claim => claim.UserId == user.Id
                        && claim.ClaimType == PlatformAccess.StaffClaim && claim.ClaimValue == "true"))
                .Select(user => user.Id).ToListAsync(cancellationToken).ConfigureAwait(false);

            foreach (var id in staff)
            {
                names[id] = IAccountDisplayNames.PlatformSupport;
            }
        }

        return names;
    }
}
