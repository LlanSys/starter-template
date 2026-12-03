using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;

namespace ST.Application.Features.IAM.Users.Commands;

/// <summary>
/// Removes one of the signed-in user's own passkeys. The passkey list bypasses the cache, so nothing cached changes.
/// </summary>
public sealed record RemovePasskeyCommand(Guid PasskeyId) : IRequest<AppResponse<bool>>, INoCacheInvalidation;
