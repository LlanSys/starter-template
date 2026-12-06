using ST.Application.Contracts.Interfaces.Common;
using MediatR;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.Shared.Dashboard;

namespace ST.Application.Features.Shared.WorkTasks;

public sealed record GetTaskAssigneesQuery(DashboardTaskKey Task, string? Search) : IRequest<AppResponse<IReadOnlyList<DashboardTaskAssigneeResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Assignee options depend on the acting user's live permissions.";
}
