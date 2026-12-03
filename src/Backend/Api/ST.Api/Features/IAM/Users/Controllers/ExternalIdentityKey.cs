using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ST.SharedKernel.Features.IAM.ExternalSignIn;

namespace ST.Api.Features.IAM.Users.Controllers;

/// <summary>
/// The stable key an external identity is linked by; never the email address.
/// Microsoft: the directory (<c>tid</c>) and the user's object id in it (<c>oid</c>), which SCIM would also use.
/// Google: the validated issuer and subject.
/// </summary>
internal static class ExternalIdentityKey
{
    internal static string? For(string provider, ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        if (provider == ExternalSignInProviders.Microsoft)
        {
            return Guid.TryParse(principal.FindFirstValue("tid"), out var directory) && directory != Guid.Empty
                && Guid.TryParse(principal.FindFirstValue("oid"), out var user) && user != Guid.Empty
                    ? Hash($"entra\n{directory:D}\n{user:D}")
                    : null;
        }

        var issuer = principal.FindFirstValue("st_validated_issuer");
        var subject = principal.FindFirstValue("sub");

        return string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject) ? null : Hash($"{issuer}\n{subject}");
    }

    private static string Hash(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}
