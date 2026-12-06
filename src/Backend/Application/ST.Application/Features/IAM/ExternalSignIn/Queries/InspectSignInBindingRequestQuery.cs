using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;

namespace ST.Application.Features.IAM.ExternalSignIn.Queries;

/// <summary>
/// Checks a binding link in the current workspace without consuming it, and returns its provider. Never cached: the
/// link's state changes when it is used or revoked.
/// </summary>
public sealed record InspectSignInBindingRequestQuery(string Ticket) : IRequest<AppResponse<string>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Binding tickets are single-use security tokens; a stale read could accept a spent ticket.";
}
