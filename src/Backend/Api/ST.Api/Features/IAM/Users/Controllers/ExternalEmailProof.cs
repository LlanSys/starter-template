using System.Security.Claims;

namespace ST.Api.Features.IAM.Users.Controllers;

/// <summary>
/// Decides whether a provider's email claim proves that the person controls the address. It is used only to accept a
/// first-administrator invitation; accounts are never linked or found by email.
/// </summary>
/// <remarks>
/// Google sets <c>email_verified</c>. Microsoft Entra lets any directory administrator set a user's email to any
/// address, so its <c>email</c> claim proves nothing on its own: it counts only when the optional <c>xms_edov</c>
/// ("email domain owner verified") claim, configured on the app registration, is true.
/// </remarks>
internal static class ExternalEmailProof
{
    internal static string? VerifiedEmail(string provider, ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var email = principal.FindFirstValue("email")?.Trim();

        if (string.IsNullOrEmpty(email))
        {
            return null;
        }

        var proof = provider switch
        {
            "Google" => principal.FindFirstValue("email_verified"),
            "EntraId" => principal.FindFirstValue("xms_edov"),
            _ => null
        };

        return IsTrue(proof) ? email : null;
    }

    private static bool IsTrue(string? value)
    {
        return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1";
    }
}
