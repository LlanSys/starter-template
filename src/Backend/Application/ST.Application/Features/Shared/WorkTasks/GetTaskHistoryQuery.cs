using ST.Application.Contracts.Interfaces.Common;
using MediatR;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.Shared.Dashboard;

namespace ST.Application.Features.Shared.WorkTasks;

public sealed record GetTaskHistoryQuery(DashboardTaskKey Task) : IRequest<AppResponse<IReadOnlyList<DashboardTaskHistoryResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Task history must include actions taken since the last read.";
}
