using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;
using MediatR;

namespace ST.Application.Features.IAM.ExternalSignIn.Queries;

/// <summary>
/// Roles the current administrator may choose for accounts created on first sign-in. Never cached: it depends on the
/// caller's own grants.
/// </summary>
public sealed record GetAutoJoinRolesQuery : IRequest<AppResponse<IReadOnlyList<SignInAutoJoinRoleResponse>>>, ICachableRequest
{
    public string CacheGroup => "sign-in-auto-join-roles";
    public string Discriminator => string.Empty;
    public string? CacheUserId => null;
    public bool IsVersioned => false;
    public bool BypassCache => true;
}
