using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using ST.Api.Features.IAM.Users.Controllers;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Extensions;
using ST.Infrastructure.Features.IAM.ExternalSignIn.Services;

namespace ST.Tests.Unit.Infrastructure.IAM;

/// <summary>
/// Multi-tenant Microsoft sign-in (delivery step 3): each token's issuer must be its own directory's v2 issuer, and
/// identities are keyed by directory and object id so the same person in two directories never shares a link.
/// </summary>
public sealed class MultiTenantMicrosoftSignInTests
{
    private const string Directory = "72f988bf-86f1-41af-91ab-2d7cd011db47";
    private const string OtherDirectory = "0b0f4f27-6c7e-4f1d-9a8f-3d3c2b1a0e99";
    private const string ObjectId = "5d2a1c3b-4e5f-4a6b-8c7d-9e0f1a2b3c4d";

    [Fact]
    public void IssuerMustBeTheTokensOwnDirectory()
    {
        Assert.True(MicrosoftIssuer.IsValid($"https://login.microsoftonline.com/{Directory}/v2.0", Directory));
        Assert.True(MicrosoftIssuer.IsValid($"https://login.microsoftonline.com/{Directory}/v2.0", Directory.ToUpperInvariant()));
    }

    [Theory]
    [InlineData("https://login.microsoftonline.com/" + OtherDirectory + "/v2.0", Directory)]
    [InlineData("https://sts.windows.net/" + Directory + "/", Directory)]
    [InlineData("https://login.microsoftonline.com/" + Directory, Directory)]
    [InlineData("https://login.microsoftonline.com/organizations/v2.0", Directory)]
    [InlineData("https://login.microsoftonline.com/{tenantid}/v2.0", "{tenantid}")]
    [InlineData("https://login.microsoftonline.com/00000000-0000-0000-0000-000000000000/v2.0", "00000000-0000-0000-0000-000000000000")]
    [InlineData("https://login.microsoftonline.com/" + Directory + "/v2.0", null)]
    [InlineData(null, Directory)]
    public void AnyOtherIssuerIsRejected(string? issuer, string? tenantId)
    {
        Assert.False(MicrosoftIssuer.IsValid(issuer, tenantId));
    }

    [Fact]
    public void ValidatorReadsTheTenantIdFromTheTokenItself()
    {
        var token = new JwtSecurityToken(claims: [new Claim("tid", Directory)]);
        var issuer = $"https://login.microsoftonline.com/{Directory}/v2.0";

        Assert.Equal(issuer, MicrosoftIssuer.Validate(issuer, token, new TokenValidationParameters()));
        Assert.Throws<SecurityTokenInvalidIssuerException>(() => MicrosoftIssuer.Validate(
            $"https://login.microsoftonline.com/{OtherDirectory}/v2.0", token, new TokenValidationParameters()));
        Assert.Throws<SecurityTokenInvalidIssuerException>(() => MicrosoftIssuer.Validate(
            issuer, new JwtSecurityToken(), new TokenValidationParameters()));
    }

    [Fact]
    public void MicrosoftIdentityIsKeyedByDirectoryAndObjectId()
    {
        var key = ExternalIdentityKey.For("EntraId", Principal(("tid", Directory), ("oid", ObjectId), ("sub", "pairwise-a")));
        var sameUserOtherSubject = ExternalIdentityKey.For("EntraId", Principal(("tid", Directory.ToUpperInvariant()), ("oid", ObjectId), ("sub", "pairwise-b")));
        var sameObjectOtherDirectory = ExternalIdentityKey.For("EntraId", Principal(("tid", OtherDirectory), ("oid", ObjectId)));

        Assert.NotNull(key);
        Assert.Equal(key, sameUserOtherSubject);
        Assert.NotEqual(key, sameObjectOtherDirectory);
    }

    [Theory]
    [InlineData(null, ObjectId)]
    [InlineData(Directory, null)]
    [InlineData("not-a-guid", ObjectId)]
    [InlineData(Directory, "00000000-0000-0000-0000-000000000000")]
    public void MicrosoftIdentityWithoutValidDirectoryAndObjectIdHasNoKey(string? tid, string? oid)
    {
        Assert.Null(ExternalIdentityKey.For("EntraId", Principal(("tid", tid), ("oid", oid), ("sub", "subject"),
            ("st_validated_issuer", "https://login.microsoftonline.com/" + Directory + "/v2.0"))));
    }

    [Fact]
    public void GoogleIdentityStaysKeyedByIssuerAndSubject()
    {
        var key = ExternalIdentityKey.For("Google", Principal(("st_validated_issuer", "https://accounts.google.com"), ("sub", "123")));

        Assert.NotNull(key);
        Assert.NotEqual(key, ExternalIdentityKey.For("Google", Principal(("st_validated_issuer", "https://accounts.google.com"), ("sub", "456"))));
        Assert.Null(ExternalIdentityKey.For("Google", Principal(("sub", "123"))));
        Assert.Null(ExternalIdentityKey.For("Google", Principal(("st_validated_issuer", "https://accounts.google.com"))));
    }

    [Fact]
    public void EntraSettingsNeedOnlyTheMultiTenantAppCredentials()
    {
        Assert.True(DependencyInjection.IsValidEntraIdSettings(new EntraIdSettings { Enabled = false }));
        Assert.True(DependencyInjection.IsValidEntraIdSettings(new EntraIdSettings { Enabled = true, ClientId = "app", ClientSecret = "secret" }));
        Assert.False(DependencyInjection.IsValidEntraIdSettings(new EntraIdSettings { Enabled = true, ClientId = "app" }));
        Assert.Equal("https://login.microsoftonline.com/organizations/v2.0", EntraIdSettings.Authority);
    }

    [Fact]
    public void DirectoryBindingIsEnforcedByDefault()
    {
        Assert.True(new ExternalSignInSettings().RequireDirectoryBinding);
    }

    private static ClaimsPrincipal Principal(params (string Type, string? Value)[] claims)
    {
        return new ClaimsPrincipal(new ClaimsIdentity(claims.Where(claim => claim.Value is not null)
            .Select(claim => new Claim(claim.Type, claim.Value!)), "external"));
    }
}
