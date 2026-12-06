using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Utilities;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Permissions.Dtos;
using MediatR;

namespace ST.Application.Features.IAM.Permissions.Queries;

public sealed record GetRolePermissionsQuery(string RoleId, string UserId)
    : IRequest<AppResponse<RolePermissionsResponse>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Role grants are security-sensitive; administrators must see what is in force.";
}
