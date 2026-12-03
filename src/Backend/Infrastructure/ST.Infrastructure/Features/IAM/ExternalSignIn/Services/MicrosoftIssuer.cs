using System.IdentityModel.Tokens.Jwt;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.Services;

/// <summary>
/// Multi-tenant Microsoft tokens come from many directories, so there is no single valid issuer. Instead of switching
/// issuer validation off, each token's issuer must be exactly the v2 issuer of the directory named in its own
/// <c>tid</c> claim. Which directories may enter a workspace is decided afterwards by its bindings.
/// </summary>
internal static class MicrosoftIssuer
{
    internal static string Validate(string issuer, SecurityToken token, TokenValidationParameters parameters)
    {
        if (IsValid(issuer, TenantIdOf(token)))
        {
            return issuer;
        }

        throw new SecurityTokenInvalidIssuerException("The Microsoft token issuer doesn't match its directory.")
        {
            InvalidIssuer = issuer
        };
    }

    internal static bool IsValid(string? issuer, string? tenantId)
    {
        return Guid.TryParse(tenantId, out var directory) && directory != Guid.Empty
            && string.Equals(issuer, $"https://login.microsoftonline.com/{directory:D}/v2.0", StringComparison.Ordinal);
    }

    private static string? TenantIdOf(SecurityToken token)
    {
        return token switch
        {
            JsonWebToken json => json.TryGetPayloadValue<string>("tid", out var tid) ? tid : null,
            JwtSecurityToken jwt => jwt.Payload.TryGetValue("tid", out var tid) ? tid as string : null,
            _ => null
        };
    }
}
