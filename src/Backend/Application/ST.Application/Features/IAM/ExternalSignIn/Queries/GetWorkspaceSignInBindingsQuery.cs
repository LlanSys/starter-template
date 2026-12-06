using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;
using MediatR;

namespace ST.Application.Features.IAM.ExternalSignIn.Queries;

/// <summary>Platform staff view of another workspace's bindings and pending links. Never cached.</summary>
public sealed record GetWorkspaceSignInBindingsQuery(Guid TenantId) : IRequest<AppResponse<SignInBindingsResponse>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Sign-in directory bindings enforce which identities may enter; edits must apply immediately.";
}
