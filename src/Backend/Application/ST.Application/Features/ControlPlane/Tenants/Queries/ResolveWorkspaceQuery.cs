using MediatR;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;
using ST.Application.Contracts.Interfaces.Common;
namespace ST.Application.Features.ControlPlane.Tenants.Queries;
public sealed record ResolveWorkspaceQuery(string? Identifier, Guid? TenantId) : IRequest<AppResponse<WorkspaceInfoResponse>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Workspace routing is the pre-sign-in tenant lookup; a stale entry could route to the wrong tenant.";
}
