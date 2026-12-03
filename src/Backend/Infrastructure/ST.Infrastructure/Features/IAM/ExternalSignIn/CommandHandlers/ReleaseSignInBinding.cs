using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ST.Application.Features.IAM.ExternalSignIn.Commands;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Contracts.Implementations.Common;
using ST.Infrastructure.Logging;
using ST.SharedKernel.Dtos.Common;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.CommandHandlers;

/// <summary>
/// Platform staff release a binding in another workspace, for example a domain claimed by the wrong workspace. The
/// write runs in a scope for that workspace only, records the vendor actor and the written reason, and is audited.
/// </summary>
internal sealed class ReleaseSignInBinding(
    IServiceScopeFactory scopes,
    ICurrentActorProvider actor,
    TimeProvider clock,
    ILogger<ReleaseSignInBinding> logger) : IRequestHandler<ReleaseSignInBindingCommand, AppResponse<bool>>
{
    public async Task<AppResponse<bool>> Handle(ReleaseSignInBindingCommand request, CancellationToken cancellationToken)
    {
        var vendorActor = actor.ActorId;

        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<WorkspaceTenantOverride>().TenantId = request.TenantId;
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IIamUnitOfWork>();

        var binding = await unitOfWork.SignInBindingRepository
            .FirstOrDefaultAsync(item => item.Id == request.BindingId && item.TenantId == request.TenantId, cancellationToken)
            .ConfigureAwait(false);

        if (binding is null)
        {
            return AppResponses.NotFound<bool>("Binding not found.");
        }

        binding.Release(vendorActor, clock.GetUtcNow(), request.Reason);
        await unitOfWork.SignInBindingRepository.UpdateAsync(binding, cancellationToken).ConfigureAwait(false);
        await unitOfWork.CompleteAsync(cancellationToken).ConfigureAwait(false);

        SecurityLogDefinitions.LogSecurityEvent(logger, "SignInBindingReleased", vendorActor,
            $"{binding.Provider} binding {binding.Id} released from workspace {request.TenantId} by platform staff");

        return AppResponses.Success("Binding released.", true);
    }
}
