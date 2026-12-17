using ST.Application.Features.IAM.Users.Queries;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Features.IAM.Users.Enums;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;
using ST.SharedKernel.Dtos.Common;
using MediatR;
using Microsoft.AspNetCore.Identity;

namespace ST.Infrastructure.Features.IAM.AspNetCoreIdentity.QueryHandlers;

/// <summary>Validates an account invitation link without using it.</summary>
internal sealed class InspectAccountInvitation(
    UserManager<AppUser> users,
    ICurrentTenantProvider tenantProvider,
    IControlPlaneUnitOfWork controlPlane) : IRequestHandler<InspectAccountInvitationQuery, AppResponse<bool>>
{
    public async Task<AppResponse<bool>> Handle(InspectAccountInvitationQuery request, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(request.UserId).ConfigureAwait(false);

        if (user is null || user.Kind != AccountKind.Human || !user.IsActive || user.IsDeleted || user.EmailConfirmed
            || user.TenantId == Guid.Empty || user.TenantId != tenantProvider.TenantId)
        {
            return Rejected();
        }

        if (await controlPlane.Tenants.AnyAsync(tenant => tenant.Id == user.TenantId && tenant.AdministratorUserId == user.Id,
            cancellationToken).ConfigureAwait(false))
        {
            return Rejected();
        }

        return await users.VerifyUserTokenAsync(user, TokenOptions.DefaultProvider, AccountInvitation.Purpose(user), request.Token)
            .ConfigureAwait(false)
            ? AppResponses.Success(true)
            : Rejected();
    }

    private static AppResponse<bool> Rejected()
    {
        return AppResponses.Failure<bool>("The invitation is invalid or expired.");
    }
}
