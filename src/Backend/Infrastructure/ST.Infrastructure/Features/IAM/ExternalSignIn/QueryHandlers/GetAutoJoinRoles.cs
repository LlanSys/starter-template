using MediatR;
using ST.Application.Features.IAM.ExternalSignIn.Queries;
using ST.Infrastructure.Features.IAM.Authorization;
using ST.Infrastructure.Features.IAM.ExternalSignIn.Services;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.QueryHandlers;

/// <summary>Low-privilege roles the caller could also assign to a person directly (existing delegation rules).</summary>
internal sealed class GetAutoJoinRoles(AutoJoinRoles roles, IamDelegation delegation)
    : IRequestHandler<GetAutoJoinRolesQuery, AppResponse<IReadOnlyList<SignInAutoJoinRoleResponse>>>
{
    public async Task<AppResponse<IReadOnlyList<SignInAutoJoinRoleResponse>>> Handle(GetAutoJoinRolesQuery request,
        CancellationToken cancellationToken)
    {
        var allowed = new List<SignInAutoJoinRoleResponse>();

        foreach (var (id, name) in await roles.ListEligibleAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await delegation.CanChangeRolesAsync([], [name], cancellationToken).ConfigureAwait(false))
            {
                allowed.Add(new SignInAutoJoinRoleResponse(id, name));
            }
        }

        return AppResponses.Success<IReadOnlyList<SignInAutoJoinRoleResponse>>(allowed);
    }
}
