using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Utilities;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using MediatR;

namespace ST.Application.Features.IAM.Users.Queries;

/// <summary>Resolves identifiers to directory entries; identifiers outside the current workspace are ignored.</summary>
public sealed record ResolveStaffDirectoryQuery(IReadOnlyList<string> Ids) : IRequest<AppResponse<IReadOnlyList<DirectoryUserResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "The staff directory is access-controlled and must reflect account and role changes immediately.";
}
