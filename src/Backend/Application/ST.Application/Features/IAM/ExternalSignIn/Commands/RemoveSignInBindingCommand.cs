using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;

namespace ST.Application.Features.IAM.ExternalSignIn.Commands;

/// <summary>Removes a directory or domain binding from the current workspace (soft delete).</summary>
public sealed record RemoveSignInBindingCommand(Guid BindingId) : IRequest<AppResponse<bool>>, INoCacheInvalidation;
