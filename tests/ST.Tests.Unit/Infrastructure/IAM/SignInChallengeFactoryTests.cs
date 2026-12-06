using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Extensions;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;

namespace ST.Tests.Unit.Infrastructure.IAM;

/// <summary>
/// The two-factor challenge token proves the first sign-in factor for one user in one workspace, for five minutes and
/// only until the security stamp changes. It has its own audience, so it is never an access token and an access token
/// is never a challenge.
/// </summary>
public sealed class SignInChallengeFactoryTests
{
    private static readonly JwtSettings Settings = new()
    {
        Secret = "challenge-factory-test-signing-key-0123456789abcdef0123456789abcdef",
        Issuer = "https://issuer.test",
        Audience = "https://audience.test",
        ClockSkew = 0
    };

    private readonly JwtService _jwt = new(Options.Create(Settings), NullLogger<JwtService>.Instance, TimeProvider.System);
    private readonly SignInChallengeFactory _factory;

    public SignInChallengeFactoryTests()
    {
        _factory = new SignInChallengeFactory(_jwt, TimeProvider.System);
    }

    [Fact]
    public async Task AFreshChallengeProvesTheFirstFactorForItsUser()
    {
        var user = NewUser();
        var token = await IssueAsync(user);

        var proof = _factory.Validate(user, token);

        Assert.NotNull(proof);
        Assert.True(SignInChallengeFactory.IsFirstFactorChallenge(proof, user));
    }

    [Fact]
    public async Task AChallengeIsRefusedForAnotherUserOrWorkspace()
    {
        var user = NewUser();
        var token = await IssueAsync(user);

        Assert.Null(_factory.Validate(NewUser(), token));
        user.TenantId = Guid.CreateVersion7();
        Assert.Null(_factory.Validate(user, token));
    }

    [Fact]
    public async Task AChallengeStopsProvingTheFirstFactorOnceTheStampChanges()
    {
        var user = NewUser();
        var token = await IssueAsync(user);
        user.SecurityStamp = Guid.CreateVersion7().ToString();

        var proof = _factory.Validate(user, token);

        Assert.False(proof is not null && SignInChallengeFactory.IsFirstFactorChallenge(proof, user));
    }

    [Fact]
    public void AnExpiredChallengeIsRefused()
    {
        var user = NewUser();
        var now = DateTime.UtcNow;
        var expired = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            Settings.Issuer,
            JwtService.ChallengeAudience(Settings),
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id),
                new Claim("tenant_id", user.TenantId.ToString()),
                new Claim("temp_auth", "true")
            ],
            notBefore: now.AddMinutes(-10),
            expires: now.AddMinutes(-5),
            signingCredentials: new SigningCredentials(Settings.GetSymmetricSecurityKey(), SecurityAlgorithms.HmacSha256)));

        Assert.Null(_factory.Validate(user, expired));
    }

    [Fact]
    public async Task AnAccessTokenIsNotAChallenge()
    {
        var user = NewUser();
        var accessToken = await _jwt.CreateTokenAsync(
        [
            new(ClaimTypes.NameIdentifier, user.Id),
            new("tenant_id", user.TenantId.ToString()),
            new("temp_auth", "true"),
            new("session_id", Guid.CreateVersion7().ToString())
        ]);

        Assert.Null(_factory.Validate(user, accessToken));
    }

    [Fact]
    public async Task AChallengeIsNeverAcceptedAsAnAccessToken()
    {
        var token = await IssueAsync(NewUser());
        var bearer = new JwtBearerOptions();
        DependencyInjection.ConfigureJwtBearer(bearer, Settings, TimeProvider.System);

        Assert.Throws<SecurityTokenInvalidAudienceException>(() =>
            new JwtSecurityTokenHandler().ValidateToken(token, bearer.TokenValidationParameters, out _));

        Assert.Throws<SecurityTokenInvalidAudienceException>(() => _jwt.GetPrincipalFromToken(token, validateLifetime: true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token")]
    [InlineData("a.b.c")]
    public void AMissingOrMalformedChallengeIsRefused(string? token)
    {
        Assert.Null(_factory.Validate(NewUser(), token));
    }

    private async Task<string> IssueAsync(AppUser user)
    {
        return (await _factory.CreateAsync(user)).Data!.Token;
    }

    private static AppUser NewUser()
    {
        var email = $"{Guid.CreateVersion7():N}@example.test";
        var user = AppUser.CreateAccount(DateTimeOffset.UnixEpoch, Guid.CreateVersion7(), email, "First", "Last", email, null, "test-actor");
        user.SecurityStamp = Guid.CreateVersion7().ToString();
        return user;
    }
}
