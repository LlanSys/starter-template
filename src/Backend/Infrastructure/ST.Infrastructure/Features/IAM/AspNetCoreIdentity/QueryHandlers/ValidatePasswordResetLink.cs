using ST.Application.Features.IAM.Users.Queries;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Features.IAM.Users.Enums;
using ST.Domain.Shared.Contracts.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;
using Microsoft.AspNetCore.Identity;

namespace ST.Infrastructure.Features.IAM.AspNetCoreIdentity.QueryHandlers;

/// <summary>
/// Checks a password-reset link without using it, with the same rules the reset applies. An unknown account, a revoked
/// one and a bad token get the same answer, so the endpoint does not reveal which emails have accounts.
/// </summary>
internal sealed class ValidatePasswordResetLink(UserManager<AppUser> users, ICurrentTenantProvider tenantProvider)
    : IRequestHandler<ValidatePasswordResetLinkQuery, AppResponse<bool>>
{
    public async Task<AppResponse<bool>> Handle(ValidatePasswordResetLinkQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var request = query.Request;
        var user = await users.FindByEmailAsync(request.Email.Trim()).ConfigureAwait(false);

        if (user is null || user.Kind != AccountKind.Human || !user.IsActive || user.IsDeleted || user.TenantId == Guid.Empty
            || user.TenantId != tenantProvider.TenantId)
        {
            return Unusable();
        }

        var usable = await users.VerifyUserTokenAsync(user, users.Options.Tokens.PasswordResetTokenProvider,
            UserManager<AppUser>.ResetPasswordTokenPurpose, request.Token).ConfigureAwait(false);

        return usable ? AppResponses.Success("The password link is valid.", true) : Unusable();
    }

    private static AppResponse<bool> Unusable()
    {
        return AppResponses.Failure<bool>(ValidatePasswordResetLinkQuery.UnusableMessage);
    }
}
