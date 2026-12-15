using System.Security.Claims;
using ST.Application.Features.IAM.Permissions.Commands;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Features.IAM.Contracts;
using ST.Persistence.Features.IAM.DataContext;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Permissions.Dtos;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ST.Application.Features.IAM.Users;
using ST.Infrastructure.Features.IAM.Authorization;
using ST.Infrastructure.Logging;
using ST.Application.Features.ControlPlane.Modules;
using ST.Domain.Features.ControlPlane.Modules.Entities;

namespace ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;

internal sealed class UpdateRolePermissions(
    RoleManager<AppRole> roleManager,
    IamDBContext context,
    ILogger<UpdateRolePermissions> logger, IEffectiveModulePolicy policy, IamDelegation delegation, IIamUnitOfWork unit)
    : IRequestHandler<UpdateRolePermissionsCommand, AppResponse<RolePermissionsResponse>>
{
    public async Task<AppResponse<RolePermissionsResponse>> Handle(UpdateRolePermissionsCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var role = await roleManager.FindByIdAsync(command.RoleId).ConfigureAwait(false);
            if (role is null)
            {
                return AppResponses.Failure<RolePermissionsResponse>("Role not found.");
            }

            if (RoleAccessRules.IsProtectedRole(role.Name))
            {
                return AppResponses.Failure<RolePermissionsResponse>("This role is maintained by workspace setup.");
            }

            var requestedKeys = command.Request.PermissionKeys
                .Where(static key => !string.IsNullOrWhiteSpace(key))
                .Select(static key => key.Trim().ToLowerInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var access = await policy.GetAsync(cancellationToken).ConfigureAwait(false);
            var existingClaims = (await roleManager.GetClaimsAsync(role).ConfigureAwait(false))
                .Where(static claim => claim.Type == "permission")
                .ToList();
            var existingKeys = existingClaims.Select(claim => claim.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);

            // The role may keep an optional permission of a disabled module, but not gain one.
            var dormant = requestedKeys.Where(key => existingKeys.Contains(key) && access.IsDormantOptional(role.TemplateKey, key))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var activeKeys = requestedKeys.Where(key => !dormant.Contains(key)).ToArray();

            if (activeKeys.Any(key => !access.PermissionAvailable(key))) return AppResponses.Failure<RolePermissionsResponse>("Select permissions from enabled modules; platform permissions cannot be assigned here.");

            // A template's own permissions may come from its module's dependencies and, when optional, from any module.
            var template = access.RoleTemplate(role.TemplateKey);
            var templateKeys = (template?.PermissionKeys ?? []).Concat(template?.OptionalPermissionKeys ?? [])
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (role.ModuleKey is { } module && (!access.Modules.Contains(module)
                || activeKeys.Any(key => !templateKeys.Contains(key)
                    && !string.Equals(access.RegisteredPermissionModule(key), module, StringComparison.OrdinalIgnoreCase))))
            {
                return AppResponses.Failure<RolePermissionsResponse>("Select permissions from this role's enabled module.");
            }

            var validKeys = await context.Permissions
                .AsNoTracking()
                .Where(permission => requestedKeys.Contains(permission.Key) && permission.IsActive)

                .Select(static permission => permission.Key)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            validKeys.AddRange(access.Catalogue.Where(x => x.Kind == ModuleCatalogueKind.Permission && access.EntryAvailable(x)).Select(x => x.Key));
            validKeys.AddRange(EffectiveModuleAccess.TenantSettingsPermissions.Where(access.PermissionAvailable));
            var invalidKeys = activeKeys
                .Except(validKeys, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (invalidKeys.Count > 0)
            {
                return AppResponses.Failure<RolePermissionsResponse>($"Unknown, inactive, or out-of-scope permission(s): {string.Join(", ", invalidKeys)}.");
            }

            var removals = existingClaims.Where(claim => access.PermissionAvailable(claim.Value)
                && !requestedKeys.Contains(claim.Value, StringComparer.OrdinalIgnoreCase)).ToArray();
            var additions = requestedKeys.Where(key => !existingKeys.Contains(key)).ToArray();
            if (!delegation.CanDelegate(additions.Concat(removals.Select(claim => claim.Value))))
            {
                return AppResponses.Failure<RolePermissionsResponse>("You can only change permissions you hold in this workspace.");
            }

            return await unit.ExecuteInTransactionAsync(async () =>
            {
                // Once held, a permission is no longer pending; otherwise removing it later would not last.
                if (role.PendingOptionalPermissionKeys.Intersect(additions, StringComparer.OrdinalIgnoreCase).Any())
                {
                    role.PendingOptionalPermissionKeys = role.PendingOptionalPermissionKeys
                        .Except(additions, StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    IamGrantUpdateRejectedException.Ensure(await roleManager.UpdateAsync(role).ConfigureAwait(false));
                }

                foreach (var claim in removals)
                {
                    IamGrantUpdateRejectedException.Ensure(await roleManager.RemoveClaimAsync(role, claim).ConfigureAwait(false));
                }

                foreach (var key in additions)
                {
                    IamGrantUpdateRejectedException.Ensure(await roleManager.AddClaimAsync(role, new Claim("permission", key)).ConfigureAwait(false));
                }

                await unit.CompleteAsync(cancellationToken).ConfigureAwait(false);
                return AppResponses.Success("Role permissions updated.",
                    new RolePermissionsResponse(role.Id, role.Name ?? string.Empty, requestedKeys));
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (IamGrantUpdateRejectedException)
        {
            return AppResponses.Failure<RolePermissionsResponse>("The requested IAM changes could not be saved.");
        }
        catch (Exception ex)
        {
            ServiceLogDefinitions.LogRoleUpdateError(logger, command.RoleId, ex);
            throw;
        }
    }
}
