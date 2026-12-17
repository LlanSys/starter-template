using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;

namespace ST.Application.Features.IAM.Users.Commands;

/// <summary>
/// Accepts an ordinary account invitation with Microsoft or Google instead of a password. The provider must prove the
/// invited email (<c>ExternalEmailProof</c>); the provider identity is then connected and a sign-in exchange code is
/// returned. Never set from a request body: the values come from the validated provider callback.
/// </summary>
public sealed record AcceptAccountInvitationWithProviderCommand(
    string UserId, string Token, string Provider, string ProviderKey, string? VerifiedEmail)
    : IRequest<AppResponse<string>>, INoCacheInvalidation;
