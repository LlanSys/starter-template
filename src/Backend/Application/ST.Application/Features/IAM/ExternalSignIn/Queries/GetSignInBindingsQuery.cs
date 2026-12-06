using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;
using MediatR;

namespace ST.Application.Features.IAM.ExternalSignIn.Queries;

/// <summary>Bindings and pending binding links of the current workspace. Never cached: it is security state.</summary>
public sealed record GetSignInBindingsQuery : IRequest<AppResponse<SignInBindingsResponse>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Sign-in directory bindings enforce which identities may enter; edits must apply immediately.";
}
