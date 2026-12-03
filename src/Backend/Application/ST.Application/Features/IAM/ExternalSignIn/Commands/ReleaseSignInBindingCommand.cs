using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;

namespace ST.Application.Features.IAM.ExternalSignIn.Commands;

/// <summary>
/// Platform staff release of another workspace's binding, to settle a dispute. Audited with the vendor actor and a
/// written reason.
/// </summary>
public sealed record ReleaseSignInBindingCommand(Guid TenantId, Guid BindingId, string Reason)
    : IRequest<AppResponse<bool>>, INoCacheInvalidation;
