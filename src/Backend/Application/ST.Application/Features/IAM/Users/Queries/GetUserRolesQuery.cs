using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Utilities;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using MediatR;

namespace ST.Application.Features.IAM.Users.Queries;

public sealed record GetUserRolesQuery(string UserId, string RequestedBy)
    : IRequest<AppResponse<UserRolesResponse>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "User role assignments are security-sensitive and must show current state.";
}
