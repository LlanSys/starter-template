using MediatR;
using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;

namespace ST.Application.Features.ControlPlane.Tenants.Queries;

/// <summary>Lists the workspace roles that gain permissions if the module is enabled. Changes nothing.</summary>
public sealed record PreviewTenantModuleQuery(Guid TenantId, string ModuleKey)
    : IRequest<AppResponse<ModuleAccessPreviewResponse>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "The operator confirms a permission change against the roles as they are now.";
}
