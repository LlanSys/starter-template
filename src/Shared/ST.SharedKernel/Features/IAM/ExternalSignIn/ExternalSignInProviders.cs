namespace ST.SharedKernel.Features.IAM.ExternalSignIn;

/// <summary>The external sign-in providers, named as their authentication schemes.</summary>
public static class ExternalSignInProviders
{
    public const string Microsoft = "EntraId";
    public const string Google = "Google";

    public static bool IsKnown(string? provider)
    {
        return provider is Microsoft or Google;
    }
}
