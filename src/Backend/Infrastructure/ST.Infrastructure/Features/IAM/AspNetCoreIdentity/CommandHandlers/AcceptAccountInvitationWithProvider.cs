using ST.Application.Features.IAM.Users.Commands;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Features.IAM.Users.Enums;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;
using ST.Infrastructure.Logging;
using ST.SharedKernel.Dtos.Common;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;

/// <summary>
/// Accepts an ordinary account invitation with Microsoft or Google. The invitation link proves the person was invited;
/// the provider must prove the same email. The provider identity is connected, the email confirmed, the link used up
/// (new security stamp) and a sign-in exchange code issued. Accounts are never found or linked by email alone.
/// </summary>
internal sealed class AcceptAccountInvitationWithProvider(
    UserManager<AppUser> users,
    IIamUnitOfWork unitOfWork,
    ICurrentTenantProvider tenantProvider,
    IControlPlaneUnitOfWork controlPlane,
    SsoCodeStore codes,
    TimeProvider clock,
    ILogger<AcceptAccountInvitationWithProvider> logger) : IRequestHandler<AcceptAccountInvitationWithProviderCommand, AppResponse<string>>
{
    public async Task<AppResponse<string>> Handle(AcceptAccountInvitationWithProviderCommand command, CancellationToken cancellationToken)
    {
        if (command.Provider is not ("EntraId" or "Google"))
        {
            return Rejected();
        }

        var user = await users.FindByIdAsync(command.UserId).ConfigureAwait(false);

        if (user is null || user.Kind != AccountKind.Human || !user.IsActive || user.IsDeleted || user.EmailConfirmed
            || user.TenantId == Guid.Empty || user.TenantId != tenantProvider.TenantId
            || await users.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            return Rejected();
        }

        if (await controlPlane.Tenants.AnyAsync(tenant => tenant.Id == user.TenantId && tenant.AdministratorUserId == user.Id,
            cancellationToken).ConfigureAwait(false))
        {
            return Rejected();
        }

        if (!await users.VerifyUserTokenAsync(user, TokenOptions.DefaultProvider, AccountInvitation.Purpose(user), command.Token)
            .ConfigureAwait(false))
        {
            return Rejected();
        }

        if (string.IsNullOrWhiteSpace(command.VerifiedEmail)
            || !string.Equals(command.VerifiedEmail.Trim(), user.Email, StringComparison.OrdinalIgnoreCase))
        {
            SecurityLogDefinitions.LogSecurityEvent(logger, "AccountInvitationProviderEmailMismatch", user.Id,
                $"{command.Provider} did not prove the invited email");

            return AppResponses.Failure<string>("Sign in with the Microsoft or Google account your invitation was sent to.");
        }

        if (await users.FindByLoginAsync(command.Provider, command.ProviderKey).ConfigureAwait(false) is not null)
        {
            return AppResponses.Failure<string>("This Microsoft or Google account is already connected to another account.");
        }

        var now = clock.GetUtcNow();

        try
        {
            await unitOfWork.ExecuteInTransactionAsync(async () =>
            {
                user.EmailConfirmed = true;
                user.RequirePasswordChange = false;
                user.MarkUpdated(now, user.Id);
                Ensure(await users.AddLoginAsync(user, new UserLoginInfo(command.Provider, command.ProviderKey, command.Provider))
                    .ConfigureAwait(false));

                // A new security stamp uses up the invitation link.
                Ensure(await users.UpdateSecurityStampAsync(user).ConfigureAwait(false));
                await AccountAccessCleanup.StageAsync(unitOfWork, user.Id, user.Id, "Account invitation accepted", now, cancellationToken)
                    .ConfigureAwait(false);

                await unitOfWork.CompleteAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (InvitationRejectedException)
        {
            return Rejected();
        }

        SecurityLogDefinitions.LogSecurityEvent(logger, "AccountInvitationAcceptedWithProvider", user.Id,
            $"Invitation accepted with {command.Provider}");

        return AppResponses.Success(await codes.IssueAsync(user, null, cancellationToken).ConfigureAwait(false));
    }

    private static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvitationRejectedException();
        }
    }

    private static AppResponse<string> Rejected()
    {
        return AppResponses.Failure<string>("The invitation is invalid or expired.");
    }

    private sealed class InvitationRejectedException : Exception
    {
    }
}
