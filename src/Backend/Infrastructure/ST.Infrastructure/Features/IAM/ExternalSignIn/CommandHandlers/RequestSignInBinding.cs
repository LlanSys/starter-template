using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ST.Application.Features.IAM.ExternalSignIn.Commands;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.ExternalSignIn.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Logging;
using ST.Infrastructure.Security;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.CommandHandlers;

/// <summary>
/// Gate 1: creates a single-use binding link for the current workspace. The ticket is returned once and only its hash
/// is stored, so the link can be forwarded to the customer's directory administrator.
/// </summary>
internal sealed class RequestSignInBinding(
    IIamUnitOfWork unitOfWork,
    ICurrentTenantProvider tenant,
    ICurrentActorProvider actor,
    IOptions<ExternalSignInSettings> settings,
    TimeProvider clock,
    ILogger<RequestSignInBinding> logger) : IRequestHandler<RequestSignInBindingCommand, AppResponse<SignInBindingLinkResponse>>
{
    public async Task<AppResponse<SignInBindingLinkResponse>> Handle(RequestSignInBindingCommand request,
        CancellationToken cancellationToken)
    {
        var origin = settings.Value.PublicApiOrigin?.TrimEnd('/');

        if (string.IsNullOrWhiteSpace(origin) || tenant.TenantId == Guid.Empty)
        {
            return AppResponses.Failure<SignInBindingLinkResponse>("Directory links aren't configured on this deployment.");
        }

        var ticket = SingleUseCredential.Create();
        var bindingRequest = new SignInBindingRequest(tenant.TenantId, request.Provider, SingleUseCredential.Hash(ticket),
            actor.ActorId, clock.GetUtcNow());

        await unitOfWork.SignInBindingRequestRepository.CreateAsync(bindingRequest, cancellationToken).ConfigureAwait(false);
        await unitOfWork.CompleteAsync(cancellationToken).ConfigureAwait(false);

        SecurityLogDefinitions.LogSecurityEvent(logger, "SignInBindingRequested", actor.ActorId,
            $"{request.Provider} binding link {bindingRequest.Id} created for workspace {tenant.TenantId}");

        var link = $"{origin}/api/v1/iam/auth/sso/bind?workspace={tenant.TenantId:D}&ticket={ticket}";
        return AppResponses.Success(new SignInBindingLinkResponse(bindingRequest.Id, link, bindingRequest.ExpiresAt));
    }
}
