using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;

namespace ST.Application.Features.IAM.ExternalSignIn.Commands;

/// <summary>
/// Gate 1 of binding: a workspace administrator creates a single-use, expiring binding link for a provider. Binding
/// state is not read through any cached query.
/// </summary>
public sealed record RequestSignInBindingCommand(string Provider)
    : IRequest<AppResponse<SignInBindingLinkResponse>>, INoCacheInvalidation;
