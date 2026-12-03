using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;

namespace ST.Application.Features.IAM.ExternalSignIn.Queries;

/// <summary>
/// Checks a binding link in the current workspace without consuming it, and returns its provider. Never cached: the
/// link's state changes when it is used or revoked.
/// </summary>
public sealed record InspectSignInBindingRequestQuery(string Ticket) : IRequest<AppResponse<string>>, ICachableRequest
{
    public string CacheGroup => "sign-in-binding-links";
    public string Discriminator => string.Empty;
    public string? CacheUserId => null;
    public bool IsVersioned => false;
    public bool BypassCache => true;
}
