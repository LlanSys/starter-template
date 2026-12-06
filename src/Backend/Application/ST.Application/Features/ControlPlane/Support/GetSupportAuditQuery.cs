using MediatR;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane.Support;
using ST.Application.Contracts.Interfaces.Common;
namespace ST.Application.Features.ControlPlane.Support;
public sealed record GetSupportAuditQuery(Guid GrantId, bool Platform = false) : IRequest<AppResponse<IReadOnlyList<SupportAuditResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Support access audit must reflect actions taken during an active grant.";
}
