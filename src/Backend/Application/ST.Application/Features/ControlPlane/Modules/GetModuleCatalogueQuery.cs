using MediatR;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane.Modules.Dtos;
using ST.Application.Contracts.Interfaces.Common;
namespace ST.Application.Features.ControlPlane.Modules;
public sealed record GetModuleCatalogueQuery(string ModuleKey) : IRequest<AppResponse<IReadOnlyList<CatalogueEntryResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Operator catalogue edits must show in the next read.";
}
