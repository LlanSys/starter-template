using ST.Application.Contracts.Interfaces.Common;
using ST.SharedKernel.Dtos.Common;
using MediatR;

namespace ST.Application.Features.IAM.ExternalSignIn.Commands;

/// <summary>
/// Gate 2 of binding: completes a binding link in the current workspace from a validated, signed provider token.
/// <paramref name="DirectoryKey"/> is the token's <c>tid</c> or <c>hd</c>. For Microsoft,
/// <paramref name="ExpectedDirectoryKey"/> is the directory reported by admin consent; it is unsigned, so it is only
/// compared with the signed value and never used on its own.
/// </summary>
public sealed record CompleteSignInBindingCommand(
    string Ticket,
    string Provider,
    string DirectoryKey,
    string DirectoryLabel,
    string? ExpectedDirectoryKey) : IRequest<AppResponse<bool>>, INoCacheInvalidation;
