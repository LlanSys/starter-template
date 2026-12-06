using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Text;

namespace ST.Application.Features.IAM.Users.Contracts.Interfaces;

public interface IJwtService
{
    Task<string> CreateTokenAsync(List<Claim> userClaims);
    /// <summary>
    /// Creates a short-lived sign-in challenge token. It carries its own audience, so it is never accepted as an access
    /// token, and only <see cref="GetPrincipalFromTempToken"/> reads it.
    /// </summary>
    Task<string> CreateTempTokenAsync(List<Claim> userClaims, TimeSpan expiry);

    /// <summary>The claims of an unexpired token from <see cref="CreateTempTokenAsync"/>; <c>null</c> for anything else.</summary>
    ClaimsPrincipal? GetPrincipalFromTempToken(string token);
    string CreateRefreshToken();
    bool IsTokenValid(string token);
    ClaimsPrincipal? GetPrincipalFromToken(string token, bool validateLifetime);
    DateTimeOffset GetTokenExpiry(string token);

}
