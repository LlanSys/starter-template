using MediatR;
using Microsoft.Extensions.Logging;
using ST.Application.Features.IAM.ExternalSignIn.Commands;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.ExternalSignIn.Enums;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Features.IAM.Authorization;
using ST.Infrastructure.Features.IAM.ExternalSignIn.Services;
using ST.Infrastructure.Logging;
using ST.SharedKernel.Dtos.Common;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.CommandHandlers;

/// <summary>
/// Turns account creation on first sign-in on or off for one binding of the current workspace. The role must be
/// low-privilege and one the administrator could assign to a person directly.
/// </summary>
internal sealed class ConfigureSignInAccountCreation(
    IIamUnitOfWork unitOfWork,
    AutoJoinRoles roles,
    IamDelegation delegation,
    ICurrentActorProvider actor,
    TimeProvider clock,
    ILogger<ConfigureSignInAccountCreation> logger) : IRequestHandler<ConfigureSignInAccountCreationCommand, AppResponse<bool>>
{
    public async Task<AppResponse<bool>> Handle(ConfigureSignInAccountCreationCommand request, CancellationToken cancellationToken)
    {
        var binding = await unitOfWork.SignInBindingRepository
            .FirstOrDefaultAsync(item => item.Id == request.BindingId, cancellationToken)
            .ConfigureAwait(false);

        if (binding is null)
        {
            return AppResponses.NotFound<bool>("Binding not found.");
        }

        string? roleId = null;
        var described = "invite only";

        if (request.AutoJoin)
        {
            if (await roles.FindEligibleAsync(request.RoleId, cancellationToken).ConfigureAwait(false) is not { } role)
            {
                return AppResponses.Failure<bool>(
                    "Choose a role without administrator permissions for accounts created on first sign-in.");
            }

            if (!await delegation.CanChangeRolesAsync([], [role.Name], cancellationToken).ConfigureAwait(false))
            {
                return AppResponses.Failure<bool>("You can't give this role to new accounts.");
            }

            roleId = role.Id;
            described = $"auto-join with role {role.Id}";
        }

        binding.ConfigureAccountCreation(request.AutoJoin ? SignInAccountCreation.AutoJoin : SignInAccountCreation.InviteOnly,
            roleId, actor.ActorId, clock.GetUtcNow());
        await unitOfWork.SignInBindingRepository.UpdateAsync(binding, cancellationToken).ConfigureAwait(false);
        await unitOfWork.CompleteAsync(cancellationToken).ConfigureAwait(false);

        SecurityLogDefinitions.LogSecurityEvent(logger, "SignInAccountCreationChanged", actor.ActorId,
            $"{binding.Provider} binding {binding.Id} in workspace {binding.TenantId} set to {described}");

        return AppResponses.Success(request.AutoJoin
            ? "People from this directory now get an account on first sign-in."
            : "People from this directory now need an invitation.", true);
    }
}
