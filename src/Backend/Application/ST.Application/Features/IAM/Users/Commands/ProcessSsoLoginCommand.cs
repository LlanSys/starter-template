using ST.Application.Contracts.Interfaces.Common;
using MediatR;
using ST.SharedKernel.Dtos.Common;

namespace ST.Application.Features.IAM.Users.Commands;

/// <summary>
/// Completes a provider sign-in for the current workspace. <paramref name="DirectoryKey"/> and the name values come
/// from the same validated token; they are only used to create an account on first sign-in when the directory's
/// binding allows it.
/// </summary>
public sealed record ProcessSsoLoginCommand(
    string Provider, string ProviderKey, Guid? InvitationId = null, string? InvitationToken = null, string? VerifiedEmail = null,
    string? DirectoryKey = null, string? GivenName = null, string? FamilyName = null, string? DisplayName = null)
    : IRequest<AppResponse<string>>, INoCacheInvalidation;
