using MediatR;
using Microsoft.Extensions.DependencyInjection;
using ST.Application.Features.IAM.ExternalSignIn.Queries;
using ST.Domain.Features.IAM.Contracts;
using ST.Infrastructure.Contracts.Implementations.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.QueryHandlers;

/// <summary>Platform staff view of one workspace's bindings, read in a scope for that workspace only.</summary>
internal sealed class GetWorkspaceSignInBindings(IServiceScopeFactory scopes, TimeProvider clock)
    : IRequestHandler<GetWorkspaceSignInBindingsQuery, AppResponse<SignInBindingsResponse>>
{
    public async Task<AppResponse<SignInBindingsResponse>> Handle(GetWorkspaceSignInBindingsQuery request,
        CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<WorkspaceTenantOverride>().TenantId = request.TenantId;
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IIamUnitOfWork>();

        return AppResponses.Success(await SignInBindingListing.ReadAsync(unitOfWork, clock.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false));
    }
}
