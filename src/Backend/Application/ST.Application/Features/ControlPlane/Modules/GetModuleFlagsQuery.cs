using MediatR;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane.Modules.Dtos;
using ST.Application.Contracts.Interfaces.Common;
namespace ST.Application.Features.ControlPlane.Modules;
public sealed record GetModuleFlagsQuery(string ModuleKey) : IRequest<AppResponse<IReadOnlyList<ModuleFlagResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Module flag changes control feature access and must apply immediately.";
}
