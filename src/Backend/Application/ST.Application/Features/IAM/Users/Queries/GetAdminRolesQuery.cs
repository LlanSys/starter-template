using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using MediatR;

namespace ST.Application.Features.IAM.Users.Queries;

public sealed record GetAdminRolesQuery : IRequest<AppResponse<IReadOnlyList<AdminRoleListResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Role administration is security-sensitive and must show current state.";
}
