using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;

namespace ST.Application.Features.IAM.Users.Queries;

/// <summary>Checks an account invitation link without using it, before a Microsoft or Google acceptance starts.</summary>
public sealed record InspectAccountInvitationQuery(string UserId, string Token) : IRequest<AppResponse<bool>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Invitation links are single-use credentials and must be checked against the live account.";
}
