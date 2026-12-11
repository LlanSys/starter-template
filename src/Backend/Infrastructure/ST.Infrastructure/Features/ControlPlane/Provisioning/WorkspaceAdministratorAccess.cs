using System.Security.Claims;
using ST.Application.Features.ControlPlane.Modules;
using ST.Application.Features.ControlPlane.Tenants.Contracts;
using ST.Application.Features.IAM.Users;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.Domain.Features.ControlPlane.Tenants.Enums;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Contracts.Implementations.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ST.Infrastructure.Features.ControlPlane.Provisioning;

internal sealed partial class WorkspaceAdministratorAccess(
    IControlPlaneUnitOfWork plane,
    IServiceScopeFactory scopes,
    IOptions<OrgSettings> hostSettings,
    ILogger<WorkspaceAdministratorAccess> logger) : IWorkspaceAdministratorAccess
{
    public async Task GrantAvailableAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var hostStamp = hostSettings.Value.DeploymentStampId;
        var owned = await plane.Tenants.AnyAsync(
            tenant => tenant.Id == tenantId && tenant.Status == TenantStatus.Active
                && (!hostStamp.HasValue || tenant.DeploymentStampId == hostStamp),
            cancellationToken).ConfigureAwait(false);

        if (!owned)
        {
            return;
        }

        // A fresh scope targets the workspace's database and reads module access as committed.
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<WorkspaceTenantOverride>().TenantId = tenantId;
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
        var role = await roles.FindByNameAsync(RoleAccessRules.TenantAdministratorRole).ConfigureAwait(false);

        if (role is null || role.TenantId != tenantId || role.IsDeleted
            || role.TemplateKey != RoleAccessRules.TenantAdministratorTemplateKey)
        {
            return;
        }

        var access = await scope.ServiceProvider.GetRequiredService<IEffectiveModulePolicy>()
            .GetAsync(cancellationToken).ConfigureAwait(false);

        var held = (await roles.GetClaimsAsync(role).ConfigureAwait(false))
            .Where(claim => claim.Type == "permission")
            .Select(claim => claim.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var missing = access.AvailablePermissionKeys.Where(key => !held.Contains(key)).ToArray();

        if (missing.Length == 0)
        {
            return;
        }

        var unit = scope.ServiceProvider.GetRequiredService<IIamUnitOfWork>();
        await unit.ExecuteInTransactionAsync(async () =>
        {
            // Role claims have no unique index. Saving the role first makes a concurrent grant fail its stamp check.
            Ensure(await roles.UpdateAsync(role).ConfigureAwait(false));

            foreach (var key in missing)
            {
                Ensure(await roles.AddClaimAsync(role, new Claim("permission", key)).ConfigureAwait(false));
            }

            await unit.CompleteAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken).ConfigureAwait(false);

        LogGranted(logger, tenantId, missing.Length);
    }

    public async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        var hostStamp = hostSettings.Value.DeploymentStampId;
        var tenantIds = await plane.Tenants.ListAsync(
            query => query
                .Where(tenant => tenant.Status == TenantStatus.Active && tenant.WorkspaceVersion > 0
                    && (!hostStamp.HasValue || tenant.DeploymentStampId == hostStamp))
                .Select(tenant => tenant.Id),
            cancellationToken).ConfigureAwait(false);

        foreach (var tenantId in tenantIds)
        {
            try
            {
                await GrantAvailableAsync(tenantId, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                // One unreachable workspace must not hold back the others; the next sweep retries it.
                LogGrantFailed(logger, tenantId, exception.GetType().Name);
            }
        }
    }

    private static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("The workspace administrator role could not be updated.");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Workspace {TenantId} administrator role gained {Count} module permissions.")]
    private static partial void LogGranted(ILogger logger, Guid tenantId, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Workspace {TenantId} administrator role could not be reconciled ({FailureType}).")]
    private static partial void LogGrantFailed(ILogger logger, Guid tenantId, string failureType);
}
