using ST.SharedKernel.Features.ControlPlane.Tenants;
using System.Security.Claims;
using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using ST.Api.Common.Controllers;
using ST.Application.Features.ControlPlane.Tenants.Contracts;
using ST.Application.Features.IAM.ExternalSignIn.Contracts.Interfaces;
using ST.Application.Features.IAM.Users.Commands;
using ST.Application.Features.IAM.Users.Queries;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.Domain.Features.ControlPlane.Tenants.Enums;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Configuration;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;
using ST.SharedKernel.Features.IAM.ExternalSignIn;
using ST.SharedKernel.Features.IAM.Users.Dtos;

namespace ST.Api.Features.IAM.Users.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/iam/auth/sso")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed partial class ExternalSignInController(
    ISender sender, IAuthenticationSchemeProvider schemes, IControlPlaneUnitOfWork plane,
    IWorkspaceTenantOverride workspace, IAdministratorInvitationService invitations, IExternalIdentityConnection connections,
    IOptions<ExternalSignInSettings> configuration,
    IOptions<OrgSettings> hostSettings,
    IOptions<EntraIdSettings> entraId,
    IDataProtectionProvider dataProtection,
    ISignInDirectoryPolicy directories) : BaseController
{
    [HttpGet("providers")]
    [AllowAnonymous]
    public async Task<IActionResult> Providers()
    {
        var enabled = (await schemes.GetAllSchemesAsync().ConfigureAwait(false))
            .Where(scheme => IsProvider(scheme.Name))
            .Select(scheme => new SsoProviderResponse(scheme.Name, scheme.Name == "Google" ? "Google" : "Microsoft"))
            .ToArray();

        return HandleResponse(AppResponses.Success(enabled));
    }

    [HttpGet("login")]
    [AllowAnonymous]
    [EnableRateLimiting("LoginPolicy")]
    public Task<IActionResult> SsoLogin([FromQuery] Guid tenantId, [FromQuery] string returnUrl,
        [FromQuery] string provider, CancellationToken cancellationToken)
    {
        return StartAsync(tenantId, returnUrl, provider, null, null, null, cancellationToken);
    }

    [HttpPost("accept")]
    [AllowAnonymous]
    [EnableRateLimiting("LoginPolicy")]
    public Task<IActionResult> AcceptWithProvider([FromForm] Guid tenantId, [FromForm] string returnUrl,
        [FromForm] string provider, [FromForm] Guid invitationId, [FromForm] string invitationToken, CancellationToken cancellationToken)
    {
        return StartAsync(tenantId, returnUrl, provider, invitationId, invitationToken, null, cancellationToken);
    }

    /// <summary>Accepts an ordinary account invitation with Microsoft or Google instead of choosing a password.</summary>
    [HttpPost("accept-account")]
    [AllowAnonymous]
    [EnableRateLimiting("LoginPolicy")]
    public Task<IActionResult> AcceptAccountWithProvider([FromForm] Guid tenantId, [FromForm] string returnUrl,
        [FromForm] string provider, [FromForm] string userId, [FromForm] string token, CancellationToken cancellationToken)
    {
        return StartAsync(tenantId, returnUrl, provider, null, null, null, cancellationToken, new AccountInvitationState(userId, token));
    }

    [HttpPost("connect")]
    [Authorize]
    [EnableRateLimiting("AuthPolicy")]
    public async Task<IActionResult> PrepareConnection(ConnectExternalIdentityRequest request, CancellationToken cancellationToken)
    {
        if (!await IsEnabledAsync(request.Provider).ConfigureAwait(false))
        {
            return BadRequest("This provider is unavailable.");
        }

        return HandleResponse(await connections.StartAsync(request, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("connect/start")]
    [AllowAnonymous]
    [EnableRateLimiting("LoginPolicy")]
    public Task<IActionResult> StartConnection([FromForm] Guid tenantId, [FromForm] string returnUrl,
        [FromForm] string provider, [FromForm] string ticket, CancellationToken cancellationToken)
    {
        return StartAsync(tenantId, returnUrl, provider, null, null, ticket, cancellationToken);
    }

    [HttpGet("callback")]
    [AllowAnonymous]
    [EnableRateLimiting("LoginPolicy")]
    public async Task<IActionResult> SsoCallback(CancellationToken cancellationToken)
    {
        var external = await HttpContext.AuthenticateAsync(IdentityConstants.ExternalScheme).ConfigureAwait(false);
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme).ConfigureAwait(false);

        if (!external.Succeeded || external.Principal is null || external.Properties is null)
        {
            return BadRequest("External sign-in could not be verified.");
        }

        var items = external.Properties.Items;
        string? ReadState(string key) => items.TryGetValue(key, out var value) ? value : null;

        if (ReadState("st_binding") is { } bindingTicket)
        {
            if (!Guid.TryParse(ReadState("st_tenant"), out var bindingTenant) || ReadState("st_provider") is not { } bindingProvider
                || !await IsWorkspaceActiveAsync(bindingTenant, cancellationToken).ConfigureAwait(false)
                || !await IsEnabledAsync(bindingProvider).ConfigureAwait(false))
            {
                return BadRequest("External sign-in could not be verified for this workspace.");
            }

            return await CompleteBindingAsync(bindingTenant, bindingProvider, bindingTicket, external.Principal,
                ReadState("st_expected_directory"), cancellationToken).ConfigureAwait(false);
        }

        if (!Guid.TryParse(ReadState("st_tenant"), out var tenantId)
            || (await ValidateReturnUrlAsync(ReadState("st_return"), tenantId, cancellationToken).ConfigureAwait(false)) is not { } returnUrl
            || !await IsWorkspaceActiveAsync(tenantId, cancellationToken).ConfigureAwait(false)
            || ReadState("st_provider") is not { } provider
            || !await IsEnabledAsync(provider).ConfigureAwait(false))
        {
            return BadRequest("External sign-in could not be verified for this workspace.");
        }

        workspace.TenantId = tenantId;

        if (ExternalIdentityKey.For(provider, external.Principal) is not { } providerKey)
        {
            return Redirect(QueryHelpers.AddQueryString(returnUrl, "error", "identity"));
        }

        if (configuration.Value.RequireDirectoryBinding
            && !await IsDirectoryAllowedAsync(provider, external.Principal,
                ReadState("st_invitation") is not null || ReadState("st_account_user") is not null, cancellationToken).ConfigureAwait(false))
        {
            return Redirect(QueryHelpers.AddQueryString(returnUrl, "error", "identity"));
        }

        if (ReadState("st_connection") is { } ticket)
        {
            var linked = await connections.ConnectAsync(ticket, provider, providerKey, cancellationToken).ConfigureAwait(false);
            return Redirect(linked.IsSuccess ? QueryHelpers.AddQueryString(returnUrl, "connected", "1")
                : QueryHelpers.AddQueryString(returnUrl, "error", "connection"));
        }

        if (ReadState("st_account_user") is { } invitedUserId)
        {
            var accepted = await sender.Send(new AcceptAccountInvitationWithProviderCommand(invitedUserId,
                ReadState("st_account_token") ?? string.Empty, provider, providerKey,
                ExternalEmailProof.VerifiedEmail(provider, external.Principal)), cancellationToken).ConfigureAwait(false);

            return Redirect(accepted.IsSuccess && accepted.Data is not null
                ? QueryHelpers.AddQueryString(returnUrl, "code", accepted.Data)
                : QueryHelpers.AddQueryString(returnUrl, "error", ExternalSignInErrors.Invitation));
        }

        var invitationId = Guid.TryParse(ReadState("st_invitation"), out var parsed) ? (Guid?)parsed : null;
        var verifiedEmail = ExternalEmailProof.VerifiedEmail(provider, external.Principal);
        var principal = external.Principal;

        var result = await sender.Send(new ProcessSsoLoginCommand(provider, providerKey,
            invitationId, ReadState("st_invitation_token"), verifiedEmail,
            ExternalDirectory.Read(provider, principal)?.Key, principal.FindFirstValue("given_name"),
            principal.FindFirstValue("family_name"), principal.FindFirstValue("name")), cancellationToken).ConfigureAwait(false);

        if (result.IsSuccess && result.Data is not null)
        {
            return Redirect(QueryHelpers.AddQueryString(returnUrl, "code", result.Data));
        }

        // Only fixed words go in the address: the auto-join refusals people can act on, otherwise the general one.
        var error = ExternalSignInErrors.IsAutoJoinError(result.Error?.Code) ? result.Error!.Code : ExternalSignInErrors.Identity;
        return Redirect(QueryHelpers.AddQueryString(returnUrl, "error", error));
    }

    private async Task<IActionResult> StartAsync(Guid tenantId, string returnUrl, string provider,
        Guid? invitationId, string? invitationToken, string? ticket, CancellationToken cancellationToken,
        AccountInvitationState? accountInvitation = null)
    {
        if ((await ValidateReturnUrlAsync(returnUrl, tenantId, cancellationToken).ConfigureAwait(false)) is not { } destination
            || !await IsEnabledAsync(provider).ConfigureAwait(false)
            || !await IsWorkspaceActiveAsync(tenantId, cancellationToken).ConfigureAwait(false))
        {
            return BadRequest("External sign-in is unavailable for this workspace.");
        }

        workspace.TenantId = tenantId;

        if (invitationId.HasValue && (string.IsNullOrWhiteSpace(invitationToken)
            || !(await invitations.InspectAsync(new InspectAdministratorInvitationRequest(invitationId.Value, invitationToken),
                cancellationToken).ConfigureAwait(false)).IsSuccess))
        {
            return BadRequest("The invitation is unavailable.");
        }

        if (accountInvitation is { } account && (string.IsNullOrWhiteSpace(account.UserId) || string.IsNullOrWhiteSpace(account.Token)
            || account.UserId.Length > 450 || account.Token.Length > 2048
            || !(await sender.Send(new InspectAccountInvitationQuery(account.UserId, account.Token), cancellationToken)
                .ConfigureAwait(false)).IsSuccess))
        {
            return BadRequest("The invitation is unavailable.");
        }

        var callback = Url.Action(nameof(SsoCallback), values: new
        {
            version = "1"
        });

        if (string.IsNullOrWhiteSpace(callback))
        {
            return BadRequest("External sign-in is unavailable.");
        }

        var properties = new AuthenticationProperties { RedirectUri = callback };
        properties.Items["st_tenant"] = tenantId.ToString();
        properties.Items["st_return"] = destination;
        properties.Items["st_provider"] = provider;

        if (invitationId.HasValue)
        {
            properties.Items["st_invitation"] = invitationId.Value.ToString();
            properties.Items["st_invitation_token"] = invitationToken;
        }

        if (accountInvitation is { } invited)
        {
            // Authentication properties are data-protected; the link travels only inside the protected state.
            properties.Items["st_account_user"] = invited.UserId;
            properties.Items["st_account_token"] = invited.Token;
        }

        if (!string.IsNullOrEmpty(ticket))
        {
            properties.Items["st_connection"] = ticket;
        }
        return Challenge(properties, provider);
    }

    private async Task<string?> ValidateReturnUrlAsync(string? candidate, Guid tenantId, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || uri.AbsolutePath != "/iam/sso-callback"
            || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)
            || !FrontendOrigin.TryNormalize(uri.GetLeftPart(UriPartial.Authority), out var origin))
        {
            return null;
        }

        var registered = await plane.Tenants.ListAsync(query => query
            .Where(tenant => tenant.DedicatedFrontendOrigin == origin)
            .Select(tenant => new { tenant.Id, tenant.Status }).Take(2), cancellationToken).ConfigureAwait(false);

        if (registered.Count > 0)
        {
            return registered.Count == 1 && registered[0].Id == tenantId && registered[0].Status == TenantStatus.Active
                ? uri.AbsoluteUri : null;
        }

        return configuration.Value.ClientOrigins.Any(allowed => FrontendOrigin.TryNormalize(allowed, out var canonical)
            && string.Equals(canonical, origin, StringComparison.Ordinal)) ? uri.AbsoluteUri : null;
    }

    private Task<bool> IsWorkspaceActiveAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        return plane.Tenants.AnyAsync(tenant => tenant.Id == tenantId && tenant.Status == TenantStatus.Active && !tenant.IsDemo
            && (!hostSettings.Value.DeploymentStampId.HasValue
                || tenant.DeploymentStampId == hostSettings.Value.DeploymentStampId), cancellationToken);
    }

    private async Task<bool> IsEnabledAsync(string provider)
    {
        return IsProvider(provider) && await schemes.GetSchemeAsync(provider).ConfigureAwait(false) is not null;
    }

    private static bool IsProvider(string name)
    {
        return name is "EntraId" or "Google";
    }

    private readonly record struct AccountInvitationState(string UserId, string Token);
}
