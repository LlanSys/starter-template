using Microsoft.AspNetCore.Components;

namespace ST.UI.Blazor.Features.IAM.ExternalSignIn.Pages;

/// <summary>Where the API sends someone after using a directory link.</summary>
public partial class SignInBindingResult
{
    [SupplyParameterFromQuery(Name = "result")]
    public string? Result
    {
        get; set;
    }

    private SignInBindingOutcome Outcome => SignInBindingOutcome.Describe(Result);
}
