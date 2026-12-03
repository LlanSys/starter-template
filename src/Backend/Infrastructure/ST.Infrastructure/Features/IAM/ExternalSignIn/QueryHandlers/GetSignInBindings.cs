using MediatR;
using ST.Application.Features.IAM.ExternalSignIn.Queries;
using ST.Domain.Features.IAM.Contracts;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.QueryHandlers;

internal sealed class GetSignInBindings(IIamUnitOfWork unitOfWork, TimeProvider clock)
    : IRequestHandler<GetSignInBindingsQuery, AppResponse<SignInBindingsResponse>>
{
    public async Task<AppResponse<SignInBindingsResponse>> Handle(GetSignInBindingsQuery request, CancellationToken cancellationToken)
    {
        return AppResponses.Success(await SignInBindingListing.ReadAsync(unitOfWork, clock.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false));
    }
}
