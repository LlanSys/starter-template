using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;

namespace ST.Application.Features.IAM.ExternalSignIn.Commands;

/// <summary>
/// Sets whether people from a bound directory who have no account get one on first sign-in, and the role they get.
/// </summary>
public sealed record ConfigureSignInAccountCreationCommand(Guid BindingId, bool AutoJoin, string? RoleId)
    : IRequest<AppResponse<bool>>, INoCacheInvalidation;
