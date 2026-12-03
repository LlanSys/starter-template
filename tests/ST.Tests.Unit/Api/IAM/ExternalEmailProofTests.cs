using System.Security.Claims;
using ST.Api.Features.IAM.Users.Controllers;

namespace ST.Tests.Unit.Api.IAM;

/// <summary>
/// A provider email can accept a first-administrator invitation only when the provider vouches for it. Microsoft
/// Entra lets any directory administrator set a user's email, so its email counts only with <c>xms_edov=true</c>.
/// </summary>
public sealed class ExternalEmailProofTests
{
    private const string Email = "admin@example.test";

    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("1", true)]
    [InlineData("false", false)]
    [InlineData("0", false)]
    [InlineData(null, false)]
    public void MicrosoftEmailCountsOnlyWhenTheDomainOwnerIsVerified(string? edov, bool proven)
    {
        var principal = Principal(("email", Email), ("xms_edov", edov));

        Assert.Equal(proven ? Email : null, ExternalEmailProof.VerifiedEmail("EntraId", principal));
    }

    [Fact]
    public void MicrosoftIgnoresGoogleStyleVerification()
    {
        // email_verified is not a Microsoft claim; it must not stand in for xms_edov.
        var principal = Principal(("email", Email), ("email_verified", "true"));

        Assert.Null(ExternalEmailProof.VerifiedEmail("EntraId", principal));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData(null, false)]
    public void GoogleEmailCountsOnlyWhenVerified(string? verified, bool proven)
    {
        var principal = Principal(("email", Email), ("email_verified", verified));

        Assert.Equal(proven ? Email : null, ExternalEmailProof.VerifiedEmail("Google", principal));
    }

    [Fact]
    public void GoogleIgnoresMicrosoftStyleVerification()
    {
        var principal = Principal(("email", Email), ("xms_edov", "true"));

        Assert.Null(ExternalEmailProof.VerifiedEmail("Google", principal));
    }

    [Theory]
    [InlineData("EntraId", "xms_edov")]
    [InlineData("Google", "email_verified")]
    public void MissingOrBlankEmailIsNeverProven(string provider, string proofClaim)
    {
        Assert.Null(ExternalEmailProof.VerifiedEmail(provider, Principal((proofClaim, "true"))));
        Assert.Null(ExternalEmailProof.VerifiedEmail(provider, Principal(("email", "  "), (proofClaim, "true"))));
    }

    [Fact]
    public void UnknownProviderIsNeverProven()
    {
        var principal = Principal(("email", Email), ("xms_edov", "true"), ("email_verified", "true"));

        Assert.Null(ExternalEmailProof.VerifiedEmail("Other", principal));
    }

    [Fact]
    public void ProvenEmailIsTrimmed()
    {
        var principal = Principal(("email", $"  {Email} "), ("xms_edov", "true"));

        Assert.Equal(Email, ExternalEmailProof.VerifiedEmail("EntraId", principal));
    }

    private static ClaimsPrincipal Principal(params (string Type, string? Value)[] claims)
    {
        var identity = new ClaimsIdentity(claims.Where(claim => claim.Value is not null)
            .Select(claim => new Claim(claim.Type, claim.Value!)), "external");

        return new ClaimsPrincipal(identity);
    }
}
