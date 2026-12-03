using MediatR;
using Microsoft.Extensions.Logging;
using ST.Application.Features.IAM.ExternalSignIn.Commands;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Logging;
using ST.SharedKernel.Dtos.Common;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.CommandHandlers;

/// <summary>
/// Soft-deletes a binding of the current workspace. Account links stay, but can't sign in until a matching binding
/// exists again (once enforcement is on).
/// </summary>
internal sealed class RemoveSignInBinding(
    IIamUnitOfWork unitOfWork,
    ICurrentActorProvider actor,
    TimeProvider clock,
    ILogger<RemoveSignInBinding> logger) : IRequestHandler<RemoveSignInBindingCommand, AppResponse<bool>>
{
    public async Task<AppResponse<bool>> Handle(RemoveSignInBindingCommand request, CancellationToken cancellationToken)
    {
        var binding = await unitOfWork.SignInBindingRepository
            .FirstOrDefaultAsync(item => item.Id == request.BindingId, cancellationToken)
            .ConfigureAwait(false);

        if (binding is null)
        {
            return AppResponses.NotFound<bool>("Binding not found.");
        }

        binding.MarkAsDeleted(actor.ActorId, clock.GetUtcNow());
        await unitOfWork.SignInBindingRepository.UpdateAsync(binding, cancellationToken).ConfigureAwait(false);
        await unitOfWork.CompleteAsync(cancellationToken).ConfigureAwait(false);

        SecurityLogDefinitions.LogSecurityEvent(logger, "SignInBindingRemoved", actor.ActorId,
            $"{binding.Provider} binding {binding.Id} removed from workspace {binding.TenantId}");

        return AppResponses.Success("Binding removed.", true);
    }
}
