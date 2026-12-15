using MediatR;
using ST.Application.Features.ControlPlane.Tenants.Contracts;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;

namespace ST.Application.Features.ControlPlane.Tenants.Queries;

internal sealed class PreviewTenantModuleQueryHandler(IControlPlaneUnitOfWork unit, IWorkspaceAdministratorAccess access)
    : IRequestHandler<PreviewTenantModuleQuery, AppResponse<ModuleAccessPreviewResponse>>
{
    public async Task<AppResponse<ModuleAccessPreviewResponse>> Handle(PreviewTenantModuleQuery request, CancellationToken cancellationToken)
    {
        if (!await unit.Tenants.AnyAsync(tenant => tenant.Id == request.TenantId, cancellationToken).ConfigureAwait(false))
        {
            return AppResponses.NotFound<ModuleAccessPreviewResponse>("Tenant not found.");
        }

        return AppResponses.Success(await access.PreviewAsync(request.TenantId, request.ModuleKey, cancellationToken).ConfigureAwait(false));
    }
}
