using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;
using MediatR;

namespace ST.Application.Features.IAM.ExternalSignIn.Queries;

/// <summary>
/// Roles the current administrator may choose for accounts created on first sign-in. Never cached: it depends on the
/// caller's own grants.
/// </summary>
public sealed record GetAutoJoinRolesQuery : IRequest<AppResponse<IReadOnlyList<SignInAutoJoinRoleResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Auto-join roles decide the access new sign-ins receive; edits must apply immediately.";
}
