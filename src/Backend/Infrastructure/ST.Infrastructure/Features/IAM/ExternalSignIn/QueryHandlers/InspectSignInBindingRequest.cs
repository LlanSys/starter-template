using MediatR;
using ST.Application.Features.IAM.ExternalSignIn.Queries;
using ST.Domain.Features.IAM.Contracts;
using ST.Infrastructure.Security;
using ST.SharedKernel.Dtos.Common;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.QueryHandlers;

/// <summary>Validates a binding link in the current workspace without consuming it.</summary>
internal sealed class InspectSignInBindingRequest(IIamUnitOfWork unitOfWork, TimeProvider clock)
    : IRequestHandler<InspectSignInBindingRequestQuery, AppResponse<string>>
{
    public async Task<AppResponse<string>> Handle(InspectSignInBindingRequestQuery request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(request.Ticket) || request.Ticket.Length != 43)
        {
            return AppResponses.Failure<string>("This directory link isn't valid.");
        }

        var hash = SingleUseCredential.Hash(request.Ticket);
        var bindingRequest = await unitOfWork.SignInBindingRequestRepository
            .FirstOrDefaultAsync(item => item.TicketHash == hash, cancellationToken)
            .ConfigureAwait(false);

        return bindingRequest is not null && bindingRequest.IsUsable(clock.GetUtcNow())
            ? AppResponses.Success(bindingRequest.Provider)
            : AppResponses.Failure<string>("This directory link has expired, was already used or isn't valid.");
    }
}
