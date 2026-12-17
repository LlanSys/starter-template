using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Features.IAM.Users.Enums;
using ST.Domain.Shared.Contracts.Common;
using ST.Persistence.Features.IAM.DataContext;

namespace ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;

/// <summary>
/// The one definition of "an active person" in a workspace. Task assignees, the staff directory and maker-checker approvers
/// all use it; never copy these conditions into another query.
/// <list type="bullet">
/// <item><description><see cref="Person"/>: human account kind, active, not deleted, not locked out, and not a support-grant or
/// demo-workspace account. The staff directory uses this part so invited people (email not yet confirmed) still show.</description></item>
/// <item><description><see cref="Ready"/>: email confirmed, two-factor enabled, and administrator setup finished when the account
/// was invited as an administrator.</description></item>
/// <item><description>Eligible = both. Use <see cref="WhereEligible"/> in queries and <see cref="IsEligibleAsync"/> for one actor.</description></item>
/// </list>
/// Tenant scope is the caller's: add the workspace predicate (and ignore query filters when deleted accounts matter).
/// </summary>
internal sealed class ActiveHumanAccount(IamDBContext iam, ICurrentTenantProvider tenant, TimeProvider clock) : IActiveHumanAccount
{
    internal const string SupportGrantClaim = "support_grant_id";
    internal const string DemoWorkspaceClaim = "demo_workspace";

    /// <summary>Human, active, not deleted, not locked out, and not a support-grant or demo-workspace account.</summary>
    internal static Expression<Func<AppUser, bool>> Person(IamDBContext iam, DateTimeOffset now)
    {
        return user => user.Kind == AccountKind.Human && user.IsActive && !user.IsDeleted
            && (!user.LockoutEnabled || user.LockoutEnd == null || user.LockoutEnd <= now)
            && !iam.UserClaims.Any(claim => claim.UserId == user.Id && (claim.ClaimType == SupportGrantClaim
                || (claim.ClaimType == DemoWorkspaceClaim && claim.ClaimValue == "true")));
    }

    /// <summary>Email confirmed, two-factor enabled, and administrator setup finished.</summary>
    internal static Expression<Func<AppUser, bool>> Ready { get; } = user => user.EmailConfirmed && user.TwoFactorEnabled
        && (user.AdministratorInvitationId == null || user.AdministratorSetupCompletedAt != null);

    internal static IQueryable<AppUser> WherePerson(IQueryable<AppUser> users, IamDBContext iam, DateTimeOffset now)
    {
        return users.Where(Person(iam, now));
    }

    internal static IQueryable<AppUser> WhereEligible(IQueryable<AppUser> users, IamDBContext iam, DateTimeOffset now)
    {
        return users.Where(Person(iam, now)).Where(Ready);
    }

    public Task<bool> IsEligibleAsync(string actorId, CancellationToken cancellationToken)
    {
        var owner = tenant.TenantId;
        var users = iam.Users.IgnoreQueryFilters().AsNoTracking().Where(user => user.Id == actorId && user.TenantId == owner);
        return WhereEligible(users, iam, clock.GetUtcNow()).AnyAsync(cancellationToken);
    }
}
