using MediatR;
using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.Shared.Dashboard;

namespace ST.Application.Features.Shared.Dashboard;

public sealed record GetDashboardAttentionQuery(DashboardAttentionAccess Access)
    : IRequest<AppResponse<IReadOnlyList<DashboardAttentionItemResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Attention items depend on the acting user's live task and approval state.";
}
