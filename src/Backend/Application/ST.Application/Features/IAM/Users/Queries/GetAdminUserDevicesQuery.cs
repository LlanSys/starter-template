using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using MediatR;

namespace ST.Application.Features.IAM.Users.Queries;

public sealed record GetAdminUserDevicesQuery : IRequest<AppResponse<IReadOnlyList<AdminUserDeviceResponse>>>, IUncachedQuery
{
    string IUncachedQuery.CacheBypassReason => "Device listings are security-sensitive and must show revocations immediately.";
}
