using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using ST.Application.Features.IAM.ExternalSignIn.Commands;
using ST.Application.Features.IAM.ExternalSignIn.Queries;
using ST.SharedKernel.Features.ControlPlane.Tenants;
using ST.SharedKernel.Features.IAM.ExternalSignIn;

namespace ST.Api.Features.IAM.Users.Controllers;

/// <summary>
/// Binding a Microsoft directory or Google domain to a workspace (multi-tenant sign-in, delivery step 2). A workspace
/// administrator's binding link is gate 1. Gate 2 is a sign-in that produces a signed token: for Microsoft after admin
/// consent, whose reply is unsigned and therefore only cross-checked against the signed token.
/// </summary>
public sealed partial class ExternalSignInController
{
    private const string ConsentPath = "/api/v1/iam/auth/sso/bind/consent";
    private const string MicrosoftAdminConsent = "https://login.microsoftonline.com/organizations/v2.0/adminconsent";
    private static readonly TimeSpan ConsentStateLifetime = TimeSpan.FromMinutes(30);

    /// <summary>Opens a binding link. It validates the link without using it, then starts the provider step.</summary>
    [HttpGet("bind")]
    [AllowAnonymous]
    [EnableRateLimiting("LoginPolicy")]
    public async Task<IActionResult> StartBinding([FromQuery(Name = "workspace")] Guid workspaceId,
        [FromQuery] string ticket, CancellationToken cancellationToken)
    {
        if (!await IsWorkspaceActiveAsync(workspaceId, cancellationToken).ConfigureAwait(false))
        {
            return BadRequest("This directory link isn't available.");
        }

        workspace.TenantId = workspaceId;
        var inspected = await sender.Send(new InspectSignInBindingRequestQuery(ticket), cancellationToken).ConfigureAwait(false);

        if (!inspected.IsSuccess || inspected.Data is not { } provider || !await IsEnabledAsync(provider).ConfigureAwait(false))
        {
            return await BindingResultAsync(workspaceId, "invalid", cancellationToken).ConfigureAwait(false);
        }

        if (provider != ExternalSignInProviders.Microsoft)
        {
            return ChallengeBinding(workspaceId, provider, ticket, expectedDirectory: null);
        }

        var origin = configuration.Value.PublicApiOrigin?.TrimEnd('/');

        if (string.IsNullOrWhiteSpace(origin))
        {
            return BadRequest("Directory links aren't configured on this deployment.");
        }

        var state = ConsentProtector().ToTimeLimitedDataProtector()
            .Protect(JsonSerializer.Serialize(new BindingConsentState(workspaceId, ticket)), ConsentStateLifetime);

        return Redirect(QueryHelpers.AddQueryString(MicrosoftAdminConsent, new Dictionary<string, string?>
        {
            ["client_id"] = entraId.Value.ClientId,
            ["scope"] = "openid profile email",
            ["redirect_uri"] = origin + ConsentPath,
            ["state"] = state
        }));
    }

    /// <summary>
    /// Microsoft's admin-consent reply. Its <c>tenant</c> and <c>admin_consent</c> values are unsigned and only become
    /// the expectation that the signed token from the following sign-in must meet.
    /// </summary>
    [HttpGet("bind/consent")]
    [AllowAnonymous]
    [EnableRateLimiting("LoginPolicy")]
    public async Task<IActionResult> CompleteConsent([FromQuery] string? state,
        [FromQuery(Name = "admin_consent")] string? adminConsent, [FromQuery] string? tenant, [FromQuery] string? error,
        CancellationToken cancellationToken)
    {
        if (!TryReadConsentState(state, out var consent))
        {
            return BadRequest("This directory link isn't available.");
        }

        if (!string.IsNullOrEmpty(error) || !string.Equals(adminConsent, "True", StringComparison.OrdinalIgnoreCase)
            || !Guid.TryParse(tenant, out var consentedDirectory) || consentedDirectory == Guid.Empty)
        {
            return await BindingResultAsync(consent.WorkspaceId, "consent", cancellationToken).ConfigureAwait(false);
        }

        if (!await IsWorkspaceActiveAsync(consent.WorkspaceId, cancellationToken).ConfigureAwait(false)
            || !await IsEnabledAsync(ExternalSignInProviders.Microsoft).ConfigureAwait(false))
        {
            return BadRequest("This directory link isn't available.");
        }

        workspace.TenantId = consent.WorkspaceId;
        var inspected = await sender.Send(new InspectSignInBindingRequestQuery(consent.Ticket), cancellationToken)
            .ConfigureAwait(false);

        if (!inspected.IsSuccess || inspected.Data != ExternalSignInProviders.Microsoft)
        {
            return await BindingResultAsync(consent.WorkspaceId, "invalid", cancellationToken).ConfigureAwait(false);
        }

        return ChallengeBinding(consent.WorkspaceId, ExternalSignInProviders.Microsoft, consent.Ticket,
            consentedDirectory.ToString("D"));
    }

    private IActionResult ChallengeBinding(Guid workspaceId, string provider, string ticket, string? expectedDirectory)
    {
        var callback = Url.Action(nameof(SsoCallback), values: new
        {
            version = "1"
        });

        if (string.IsNullOrWhiteSpace(callback))
        {
            return BadRequest("External sign-in is unavailable.");
        }

        var properties = new AuthenticationProperties { RedirectUri = callback };
        properties.Items["st_tenant"] = workspaceId.ToString();
        properties.Items["st_provider"] = provider;
        properties.Items["st_binding"] = ticket;

        if (expectedDirectory is not null)
        {
            properties.Items["st_expected_directory"] = expectedDirectory;
        }

        return Challenge(properties, provider);
    }

    private async Task<IActionResult> CompleteBindingAsync(Guid tenantId, string provider, string ticket,
        ClaimsPrincipal principal, string? expectedDirectory, CancellationToken cancellationToken)
    {
        if (ExternalDirectory.Read(provider, principal) is not { } directory)
        {
            return await BindingResultAsync(tenantId, "directory", cancellationToken).ConfigureAwait(false);
        }

        workspace.TenantId = tenantId;
        var result = await sender.Send(new CompleteSignInBindingCommand(ticket, provider, directory.Key, directory.Label,
            expectedDirectory), cancellationToken).ConfigureAwait(false);

        var outcome = result.IsSuccess ? "connected"
            : result.Error?.Code == "SIGN_IN_DIRECTORY_TAKEN" ? "taken" : "failed";

        return await BindingResultAsync(tenantId, outcome, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Microsoft and Google sign-in and Connect are allowed only from a directory bound to the workspace. A first
    /// administrator accepting an invitation before any binding exists is protected by the verified-email rule instead.
    /// </summary>
    private async Task<bool> IsDirectoryAllowedAsync(string provider, ClaimsPrincipal principal, bool invitation,
        CancellationToken cancellationToken)
    {
        if (invitation && !await directories.HasBindingAsync(provider, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        return ExternalDirectory.Read(provider, principal) is { } directory
            && await directories.IsBoundAsync(provider, directory.Key, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends the person to the workspace's own app address, or the shared one, to see the outcome. Directory details are
    /// never put in the address.
    /// </summary>
    private async Task<IActionResult> BindingResultAsync(Guid tenantId, string result, CancellationToken cancellationToken)
    {
        var dedicated = await plane.Tenants.ListAsync(query => query
            .Where(tenant => tenant.Id == tenantId && tenant.DedicatedFrontendOrigin != null)
            .Select(tenant => tenant.DedicatedFrontendOrigin)
            .Take(1), cancellationToken).ConfigureAwait(false);

        var candidate = dedicated.FirstOrDefault() ?? configuration.Value.ClientOrigins.FirstOrDefault();

        if (candidate is null || !FrontendOrigin.TryNormalize(candidate, out var origin))
        {
            return Content(result == "connected"
                ? "Directory connected. You can close this window."
                : "The directory could not be connected. Ask your workspace administrator for a new link.");
        }

        return Redirect(QueryHelpers.AddQueryString($"{origin}/iam/sign-in-binding", "result", result));
    }

    private IDataProtector ConsentProtector()
    {
        return dataProtection.CreateProtector("ST.ExternalSignIn.BindingConsent");
    }

    private bool TryReadConsentState(string? state, out BindingConsentState consent)
    {
        consent = default;

        if (string.IsNullOrEmpty(state))
        {
            return false;
        }

        try
        {
            var json = ConsentProtector().ToTimeLimitedDataProtector().Unprotect(state);
            consent = JsonSerializer.Deserialize<BindingConsentState>(json);
            return consent.WorkspaceId != Guid.Empty && !string.IsNullOrEmpty(consent.Ticket);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            // Tampered, expired or foreign state: deliberately translated into "link not available".
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private readonly record struct BindingConsentState(Guid WorkspaceId, string Ticket);
}
