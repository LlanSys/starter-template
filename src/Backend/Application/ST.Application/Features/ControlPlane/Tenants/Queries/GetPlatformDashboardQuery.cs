using MediatR;
using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;

namespace ST.Application.Features.ControlPlane.Tenants.Queries;

public sealed record GetPlatformDashboardQuery(bool IncludeInvitations)
    : IRequest<AppResponse<PlatformDashboardResponse>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Platform totals must reflect tenant approvals, provisioning and invitations as they happen.";
}
