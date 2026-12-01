using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;

namespace ST.Application.Features.IAM.Users.Commands;

public sealed record InviteAdminUserCommand(string UserId, bool PlatformStaffWorkflow = false) : IRequest<AppResponse<bool>>, INoCacheInvalidation;
