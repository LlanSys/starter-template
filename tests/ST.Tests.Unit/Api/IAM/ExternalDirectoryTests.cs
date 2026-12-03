using System.Security.Claims;
using ST.Api.Features.IAM.Users.Controllers;

namespace ST.Tests.Unit.Api.IAM;

/// <summary>
/// A directory binding is keyed by the signed token's Microsoft <c>tid</c> or Google <c>hd</c>; nothing else counts.
/// </summary>
public sealed class ExternalDirectoryTests
{
    private const string Tenant = "72F988BF-86F1-41AF-91AB-2D7CD011DB47";

    [Fact]
    public void MicrosoftDirectoryIsTheLowerCaseTenantIdWithTheSignInDomainAsLabel()
    {
        var directory = ExternalDirectory.Read("EntraId", Principal(("tid", Tenant), ("preferred_username", "Admin@Contoso.COM")));

        Assert.Equal(("72f988bf-86f1-41af-91ab-2d7cd011db47", "contoso.com"), directory);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void MicrosoftWithoutAValidTenantIdHasNoDirectory(string? tid)
    {
        Assert.Null(ExternalDirectory.Read("EntraId", Principal(("tid", tid), ("preferred_username", "a@contoso.com"))));
    }

    [Fact]
    public void MicrosoftLabelFallsBackToTheTenantIdWithoutASignInName()
    {
        Assert.Equal(("72f988bf-86f1-41af-91ab-2d7cd011db47", "72f988bf-86f1-41af-91ab-2d7cd011db47"),
            ExternalDirectory.Read("EntraId", Principal(("tid", Tenant))));
    }

    [Fact]
    public void MicrosoftIgnoresAGoogleHostedDomain()
    {
        Assert.Null(ExternalDirectory.Read("EntraId", Principal(("hd", "contoso.com"), ("email_verified", "true"))));
    }

    [Fact]
    public void GoogleDirectoryIsTheVerifiedHostedDomain()
    {
        Assert.Equal(("example.org", "example.org"),
            ExternalDirectory.Read("Google", Principal(("hd", " Example.ORG "), ("email_verified", "true"))));
    }

    [Theory]
    [InlineData(null, "true")]
    [InlineData("", "true")]
    [InlineData("example.org", "false")]
    [InlineData("example.org", null)]
    public void GoogleNeedsAHostedDomainAndAVerifiedEmail(string? hd, string? verified)
    {
        // Consumer Gmail accounts have no hosted domain and can't be bound.
        Assert.Null(ExternalDirectory.Read("Google", Principal(("hd", hd), ("email_verified", verified))));
    }

    [Fact]
    public void GoogleIgnoresAMicrosoftTenantId()
    {
        Assert.Null(ExternalDirectory.Read("Google", Principal(("tid", Tenant), ("email_verified", "true"))));
    }

    [Fact]
    public void UnknownProviderHasNoDirectory()
    {
        Assert.Null(ExternalDirectory.Read("Other", Principal(("tid", Tenant), ("hd", "example.org"), ("email_verified", "true"))));
    }

    private static ClaimsPrincipal Principal(params (string Type, string? Value)[] claims)
    {
        return new ClaimsPrincipal(new ClaimsIdentity(claims.Where(claim => claim.Value is not null)
            .Select(claim => new Claim(claim.Type, claim.Value!)), "external"));
    }
}
