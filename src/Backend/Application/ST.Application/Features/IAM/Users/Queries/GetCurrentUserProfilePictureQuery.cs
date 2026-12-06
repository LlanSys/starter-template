using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.SharedKernel.Dtos.Common;
using MediatR;

namespace ST.Application.Features.IAM.Users.Queries;

public sealed record GetCurrentUserProfilePictureQuery(string UserId)
    : IRequest<AppResponse<ProfilePictureFile>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "A changed profile picture must show on the next read.";
}
