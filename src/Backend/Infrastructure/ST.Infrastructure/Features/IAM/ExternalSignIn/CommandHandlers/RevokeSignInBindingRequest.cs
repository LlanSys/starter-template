using MediatR;
using Microsoft.Extensions.Logging;
using ST.Application.Features.IAM.ExternalSignIn.Commands;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Logging;
using ST.SharedKernel.Dtos.Common;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.CommandHandlers;

internal sealed class RevokeSignInBindingRequest(
    IIamUnitOfWork unitOfWork,
    ICurrentActorProvider actor,
    TimeProvider clock,
    ILogger<RevokeSignInBindingRequest> logger) : IRequestHandler<RevokeSignInBindingRequestCommand, AppResponse<bool>>
{
    public async Task<AppResponse<bool>> Handle(RevokeSignInBindingRequestCommand request, CancellationToken cancellationToken)
    {
        var bindingRequest = await unitOfWork.SignInBindingRequestRepository
            .FirstOrDefaultAsync(item => item.Id == request.RequestId && item.ConsumedAt == null, cancellationToken)
            .ConfigureAwait(false);

        if (bindingRequest is null)
        {
            return AppResponses.NotFound<bool>("Binding link not found.");
        }

        bindingRequest.MarkAsDeleted(actor.ActorId, clock.GetUtcNow());
        await unitOfWork.SignInBindingRequestRepository.UpdateAsync(bindingRequest, cancellationToken).ConfigureAwait(false);
        await unitOfWork.CompleteAsync(cancellationToken).ConfigureAwait(false);

        SecurityLogDefinitions.LogSecurityEvent(logger, "SignInBindingRequestRevoked", actor.ActorId,
            $"Binding link {bindingRequest.Id} revoked");

        return AppResponses.Success("Binding link revoked.", true);
    }
}
