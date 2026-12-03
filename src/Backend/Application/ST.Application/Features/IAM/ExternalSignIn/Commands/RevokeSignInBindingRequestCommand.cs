using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;

namespace ST.Application.Features.IAM.ExternalSignIn.Commands;

/// <summary>Revokes an unused binding link in the current workspace.</summary>
public sealed record RevokeSignInBindingRequestCommand(Guid RequestId) : IRequest<AppResponse<bool>>, INoCacheInvalidation;
