using ST.Application.Features.IAM.Users.Commands;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Domain.Features.IAM.Contracts;
using ST.Infrastructure.Logging;
using ST.SharedKernel.Dtos.Common;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;

/// <summary>
/// Soft-deletes one of the signed-in user's own passkeys, so it can no longer sign in. Another user's passkey is
/// reported as not found, without revealing that it exists.
/// </summary>
internal sealed class RemovePasskey(
    IUserContextService userContext,
    IIamUnitOfWork unitOfWork,
    ILogger<RemovePasskey> logger,
    TimeProvider timeProvider) : IRequestHandler<RemovePasskeyCommand, AppResponse<bool>>
{
    public async Task<AppResponse<bool>> Handle(RemovePasskeyCommand request, CancellationToken cancellationToken)
    {
        var userId = userContext.GetCurrentContext().AppUserId;

        if (string.IsNullOrEmpty(userId))
        {
            return AppResponses.Failure<bool>("User must be authenticated to remove a passkey.");
        }

        var credential = await unitOfWork.Fido2CredentialRepository
            .FirstOrDefaultAsync(item => item.Id == request.PasskeyId && item.UserId == userId, cancellationToken)
            .ConfigureAwait(false);

        if (credential is null)
        {
            return AppResponses.Failure<bool>("Passkey not found.");
        }

        credential.MarkAsDeleted(userId, timeProvider.GetUtcNow());
        await unitOfWork.Fido2CredentialRepository.UpdateAsync(credential, cancellationToken).ConfigureAwait(false);
        await unitOfWork.CompleteAsync(cancellationToken).ConfigureAwait(false);

        SecurityLogDefinitions.LogSecurityEvent(
            logger,
            "PasskeyRemoved",
            userId,
            $"Passkey {credential.Id} removed by its owner");

        return AppResponses.Success("Passkey removed.", true);
    }
}
