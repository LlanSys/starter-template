using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ST.Api.Common.Authorization;
using ST.Api.Common.Controllers;
using ST.Application.Features.IAM.ExternalSignIn.Commands;
using ST.Application.Features.IAM.ExternalSignIn.Queries;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane;
using ST.SharedKernel.Features.IAM.ExternalSignIn;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;
using ST.SharedKernel.Features.Shared.Common.Enums;

namespace ST.Api.Features.IAM.ExternalSignIn.Controllers;

/// <summary>
/// Workspace administration of the Microsoft directories and Google domains bound for sign-in. Changes need a
/// session verified with MFA and are refused from support and Demo proxy sessions.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/iam/sign-in/bindings")]
[ApiController]
[Authorize]
public sealed class SignInBindingsController(ISender sender, IAuthenticationSchemeProvider schemes) : BaseController
{
    [HttpGet]
    [RequirePermission(SignInPermissions.View)]
    public async Task<IActionResult> GetBindings(CancellationToken cancellationToken)
    {
        return HandleResponse(await sender.Send(new GetSignInBindingsQuery(), cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("requests")]
    [RequirePermission(SignInPermissions.Manage)]
    [EnableRateLimiting("AuthPolicy")]
    public async Task<IActionResult> RequestBinding(CreateSignInBindingRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Refusal() is { } refused)
        {
            return refused;
        }

        if (!ExternalSignInProviders.IsKnown(request.Provider)
            || await schemes.GetSchemeAsync(request.Provider).ConfigureAwait(false) is null)
        {
            return HandleResponse(AppResponses.Failure<SignInBindingLinkResponse>("This provider isn't configured on this deployment."));
        }

        return HandleResponse(await sender.Send(new RequestSignInBindingCommand(request.Provider), cancellationToken)
            .ConfigureAwait(false));
    }

    [HttpDelete("requests/{requestId:guid}")]
    [RequirePermission(SignInPermissions.Manage)]
    public async Task<IActionResult> RevokeRequest(Guid requestId, CancellationToken cancellationToken)
    {
        if (Refusal() is { } refused)
        {
            return refused;
        }

        return HandleResponse(await sender.Send(new RevokeSignInBindingRequestCommand(requestId), cancellationToken)
            .ConfigureAwait(false));
    }

    [HttpDelete("{bindingId:guid}")]
    [RequirePermission(SignInPermissions.Manage)]
    public async Task<IActionResult> RemoveBinding(Guid bindingId, CancellationToken cancellationToken)
    {
        if (Refusal() is { } refused)
        {
            return refused;
        }

        return HandleResponse(await sender.Send(new RemoveSignInBindingCommand(bindingId), cancellationToken)
            .ConfigureAwait(false));
    }

    [HttpGet("auto-join-roles")]
    [RequirePermission(SignInPermissions.Manage)]
    public async Task<IActionResult> GetAutoJoinRoles(CancellationToken cancellationToken)
    {
        return HandleResponse(await sender.Send(new GetAutoJoinRolesQuery(), cancellationToken).ConfigureAwait(false));
    }

    [HttpPut("{bindingId:guid}/account-creation")]
    [RequirePermission(SignInPermissions.Manage)]
    public async Task<IActionResult> ConfigureAccountCreation(Guid bindingId, ConfigureSignInAccountCreationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Refusal() is { } refused)
        {
            return refused;
        }

        return HandleResponse(await sender.Send(new ConfigureSignInAccountCreationCommand(bindingId, request.AutoJoin,
            request.AutoJoin ? request.RoleId : null), cancellationToken).ConfigureAwait(false));
    }

    private IActionResult? Refusal()
    {
        var proxy = User.HasClaim(claim => claim.Type is "support_grant_id" or "demo_workspace");

        return !proxy && PlatformAccess.HasMfa(User)
            ? null
            : HandleResponse(AppResponses.Failure<bool>(new AppError(ErrorType.Forbidden, "SIGN_IN_BINDING_STEP_UP",
                "Sign in with multi-factor authentication to change sign-in directories.")));
    }
}
