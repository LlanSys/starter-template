using ST.UI.Blazor.Features.IAM.ExternalSignIn;

namespace ST.Tests.Unit.Frontend;

/// <summary>The binding result page shows a fixed message per outcome code and treats anything else as a failure.</summary>
public sealed class SignInBindingResultTests
{
    [Theory]
    [InlineData("connected", true, "Directory connected")]
    [InlineData("taken", false, "Already connected elsewhere")]
    [InlineData("consent", false, "Approval not granted")]
    [InlineData("directory", false, "Use a work account")]
    [InlineData("invalid", false, "Link not valid")]
    [InlineData("failed", false, "Directory not connected")]
    public void EachOutcomeHasItsOwnMessage(string result, bool succeeded, string title)
    {
        var outcome = SignInBindingOutcome.Describe(result);

        Assert.Equal(succeeded, outcome.Succeeded);
        Assert.Equal(title, outcome.Title);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("CONNECTED")]
    [InlineData("<script>")]
    public void UnknownOrForgedOutcomesAreNeverShownAsSuccess(string? result)
    {
        var outcome = SignInBindingOutcome.Describe(result);

        Assert.False(outcome.Succeeded);
        Assert.Equal("Directory not connected", outcome.Title);
    }
}
