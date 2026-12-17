using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Utilities;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using MediatR;

namespace ST.Application.Features.IAM.Users.Queries;

/// <summary>Searches active human accounts in the current workspace. The tenant comes from the request context.</summary>
public sealed record SearchStaffDirectoryQuery(string? Search, int Take) : IRequest<AppResponse<IReadOnlyList<DirectoryUserResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "The staff directory is access-controlled and must reflect account and role changes immediately.";
}
