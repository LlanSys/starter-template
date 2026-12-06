using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Utilities;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using MediatR;

namespace ST.Application.Features.IAM.Users.Queries;

public sealed record GetAdminUsersQuery(AdminUserSearchRequest SearchRequest)
    : IRequest<AppResponse<PagedResponse<AdminUserListResponse, string>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "User administration is security-sensitive; status, lock and role changes must show immediately.";
}
