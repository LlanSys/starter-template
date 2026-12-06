using MediatR;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane.Support;
using ST.Application.Contracts.Interfaces.Common;
namespace ST.Application.Features.ControlPlane.Support;
public sealed record GetSupportGrantsQuery(bool Platform = false) : IRequest<AppResponse<IReadOnlyList<SupportGrantResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Support grants gate privileged access; approval and revocation must show immediately.";
}
