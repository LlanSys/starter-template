using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;
using MediatR;

namespace ST.Application.Features.IAM.ExternalSignIn.Queries;

/// <summary>Platform staff view of another workspace's bindings and pending links. Never cached.</summary>
public sealed record GetWorkspaceSignInBindingsQuery(Guid TenantId) : IRequest<AppResponse<SignInBindingsResponse>>, ICachableRequest
{
    public string CacheGroup => "sign-in-bindings";
    public string Discriminator => TenantId.ToString("D");
    public string? CacheUserId => null;
    public bool IsVersioned => false;
    public bool BypassCache => true;
}
