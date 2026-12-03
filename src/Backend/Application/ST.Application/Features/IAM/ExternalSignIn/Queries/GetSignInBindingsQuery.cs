using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;
using MediatR;

namespace ST.Application.Features.IAM.ExternalSignIn.Queries;

/// <summary>Bindings and pending binding links of the current workspace. Never cached: it is security state.</summary>
public sealed record GetSignInBindingsQuery : IRequest<AppResponse<SignInBindingsResponse>>, ICachableRequest
{
    public string CacheGroup => "sign-in-bindings";
    public string Discriminator => string.Empty;
    public string? CacheUserId => null;
    public bool IsVersioned => false;
    public bool BypassCache => true;
}
