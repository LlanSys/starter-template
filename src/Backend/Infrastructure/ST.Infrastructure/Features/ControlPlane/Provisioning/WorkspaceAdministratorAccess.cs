using System.Security.Claims;
using ST.Application.Features.ControlPlane.Modules;
using ST.Application.Features.ControlPlane.Tenants.Contracts;
using ST.Application.Features.IAM.Users;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.Domain.Features.ControlPlane.Modules.Entities;
using ST.Domain.Features.ControlPlane.Tenants.Enums;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Contracts.Implementations.Common;
using ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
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
        if (!await IsOwnedAsync(tenantId, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        // A fresh scope targets the workspace's database and reads module access as committed.
        await using var scope = WorkspaceScope(tenantId);
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
        var access = await scope.ServiceProvider.GetRequiredService<IEffectiveModulePolicy>()
            .GetAsync(cancellationToken).ConfigureAwait(false);
        var unit = scope.ServiceProvider.GetRequiredService<IIamUnitOfWork>();

        foreach (var grant in await PlanAsync(roles, tenantId, access, cancellationToken).ConfigureAwait(false))
        {
            await unit.ExecuteInTransactionAsync(async () =>
            {
                // Role claims have no unique index. Saving the role first makes a concurrent grant fail its stamp check.
                grant.Role.PendingOptionalPermissionKeys = grant.StillPending;
                Ensure(await roles.UpdateAsync(grant.Role).ConfigureAwait(false));

                foreach (var key in grant.Missing)
                {
                    Ensure(await roles.AddClaimAsync(grant.Role, new Claim("permission", key)).ConfigureAwait(false));
                }

                await unit.CompleteAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }, cancellationToken).ConfigureAwait(false);

            LogGranted(logger, tenantId, grant.Role.Id, grant.Missing.Length);
        }
    }

    public async Task<ModuleAccessPreviewResponse> PreviewAsync(Guid tenantId, string moduleKey, CancellationToken cancellationToken)
    {
        if (!await IsOwnedAsync(tenantId, cancellationToken).ConfigureAwait(false))
        {
            return new ModuleAccessPreviewResponse(false, []);
        }

        await using var scope = WorkspaceScope(tenantId);
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
        var access = await scope.ServiceProvider.GetRequiredService<IEffectiveModulePolicy>()
            .PreviewAsync(moduleKey, cancellationToken).ConfigureAwait(false);
        var plan = await PlanAsync(roles, tenantId, access, cancellationToken).ConfigureAwait(false);
        var titles = access.Catalogue.Where(entry => entry.Kind == ModuleCatalogueKind.Permission)
            .ToDictionary(entry => entry.Key, entry => entry.Title, StringComparer.OrdinalIgnoreCase);

        return new ModuleAccessPreviewResponse(true, plan.Where(grant => grant.Missing.Length > 0)
            .Select(grant => new ModuleRoleGainResponse(grant.Role.Name!,
                grant.Missing.Select(key => titles.GetValueOrDefault(key, key)).ToArray()))
            .ToArray());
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

    /// <summary>The grant and its preview share this plan, so the operator confirms what will happen.</summary>
    private static async Task<IReadOnlyList<RoleGrant>> PlanAsync(
        RoleManager<AppRole> roles,
        Guid tenantId,
        EffectiveModuleAccess access,
        CancellationToken cancellationToken)
    {
        var plan = new List<RoleGrant>();
        var administrator = await roles.FindByNameAsync(RoleAccessRules.TenantAdministratorRole).ConfigureAwait(false);

        if (administrator is { IsDeleted: false } && administrator.TenantId == tenantId
            && administrator.TemplateKey == RoleAccessRules.TenantAdministratorTemplateKey)
        {
            var held = await HeldAsync(roles, administrator).ConfigureAwait(false);
            var missing = access.AvailablePermissionKeys.Where(key => !held.Contains(key)).ToArray();

            if (missing.Length > 0)
            {
                plan.Add(new RoleGrant(administrator, missing, administrator.PendingOptionalPermissionKeys));
            }
        }

        var waiting = await roles.Roles
            .Where(role => role.TenantId == tenantId && !role.IsDeleted && role.PendingOptionalPermissionKeys.Length > 0)
            .OrderBy(role => role.Name)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        foreach (var role in waiting.Where(role => !RoleAccessRules.IsProtectedRole(role.Name)))
        {
            // The template must still offer the permission: an operator may have withdrawn it since it was applied.
            var template = access.RoleTemplate(role.TemplateKey);
            var ready = template is null || !access.EntryAvailable(template)
                ? []
                : role.PendingOptionalPermissionKeys
                    .Where(key => template.OptionalPermissionKeys.Contains(key, StringComparer.OrdinalIgnoreCase)
                        && access.PermissionRegistered(key) && access.PermissionAvailable(key))
                    .ToArray();

            if (ready.Length > 0)
            {
                var held = await HeldAsync(roles, role).ConfigureAwait(false);
                plan.Add(new RoleGrant(role, ready.Where(key => !held.Contains(key)).ToArray(),
                    role.PendingOptionalPermissionKeys.Except(ready, StringComparer.OrdinalIgnoreCase).ToArray()));
            }
        }

        return plan;
    }

    private static async Task<HashSet<string>> HeldAsync(RoleManager<AppRole> roles, AppRole role)
    {
        return (await roles.GetClaimsAsync(role).ConfigureAwait(false))
            .Where(claim => claim.Type == "permission")
            .Select(claim => claim.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private Task<bool> IsOwnedAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var hostStamp = hostSettings.Value.DeploymentStampId;
        return plane.Tenants.AnyAsync(
            tenant => tenant.Id == tenantId && tenant.Status == TenantStatus.Active
                && (!hostStamp.HasValue || tenant.DeploymentStampId == hostStamp),
            cancellationToken);
    }

    private AsyncServiceScope WorkspaceScope(Guid tenantId)
    {
        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<WorkspaceTenantOverride>().TenantId = tenantId;
        return scope;
    }

    private static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("A workspace role could not be updated.");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Workspace {TenantId} role {RoleId} gained {Count} module permissions.")]
    private static partial void LogGranted(ILogger logger, Guid tenantId, string roleId, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Workspace {TenantId} roles could not be reconciled ({FailureType}).")]
    private static partial void LogGrantFailed(ILogger logger, Guid tenantId, string failureType);

    /// <summary>One role's pending change. <paramref name="Missing"/> can be empty when only the pending list changes.</summary>
    private sealed record RoleGrant(AppRole Role, string[] Missing, string[] StillPending);
}
