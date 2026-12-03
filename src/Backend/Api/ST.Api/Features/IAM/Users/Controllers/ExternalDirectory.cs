using System.Security.Claims;
using ST.SharedKernel.Features.IAM.ExternalSignIn;

namespace ST.Api.Features.IAM.Users.Controllers;

/// <summary>
/// Reads the directory a validated provider token comes from: Microsoft's tenant id (<c>tid</c>) or Google's hosted
/// domain (<c>hd</c>). The key is used for directory bindings; the label is only for display.
/// </summary>
internal static class ExternalDirectory
{
    internal static (string Key, string Label)? Read(string provider, ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return provider switch
        {
            ExternalSignInProviders.Microsoft => ReadMicrosoft(principal),
            ExternalSignInProviders.Google => ReadGoogle(principal),
            _ => null
        };
    }

    private static (string Key, string Label)? ReadMicrosoft(ClaimsPrincipal principal)
    {
        if (!Guid.TryParse(principal.FindFirstValue("tid"), out var tenantId) || tenantId == Guid.Empty)
        {
            return null;
        }

        var key = tenantId.ToString("D");
        var signInName = principal.FindFirstValue("preferred_username")
            ?? principal.FindFirstValue("upn")
            ?? principal.FindFirstValue("email");
        var at = signInName?.LastIndexOf('@') ?? -1;
        var label = at >= 0 && at < signInName!.Length - 1 ? signInName[(at + 1)..].ToLowerInvariant() : key;

        return (key, label);
    }

    private static (string Key, string Label)? ReadGoogle(ClaimsPrincipal principal)
    {
        var hostedDomain = principal.FindFirstValue("hd")?.Trim().ToLowerInvariant();
        var verified = string.Equals(principal.FindFirstValue("email_verified"), "true", StringComparison.OrdinalIgnoreCase);

        // Consumer Gmail accounts have no hosted domain and can't be bound.
        return verified && !string.IsNullOrEmpty(hostedDomain) ? (hostedDomain, hostedDomain) : null;
    }
}
