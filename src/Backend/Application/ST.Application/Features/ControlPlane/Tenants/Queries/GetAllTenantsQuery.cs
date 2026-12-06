using System;
using System.Collections.Generic;
using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;
using MediatR;

namespace ST.Application.Features.ControlPlane.Tenants.Queries;

public record GetAllTenantsQuery : IRequest<AppResponse<List<TenantResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Operator configuration must reflect approvals and entitlement edits immediately.";
}
