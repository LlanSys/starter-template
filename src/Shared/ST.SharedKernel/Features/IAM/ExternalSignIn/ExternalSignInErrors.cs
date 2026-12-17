namespace ST.SharedKernel.Features.IAM.ExternalSignIn;

/// <summary>
/// The <c>error</c> values the external sign-in callback can send back to the app. Only these fixed words are put in
/// the address; anything else shows the general message.
/// </summary>
public static class ExternalSignInErrors
{
    /// <summary>The sign-in could not be matched to an account in this workspace.</summary>
    public const string Identity = "identity";

    /// <summary>Connecting a provider from account security failed.</summary>
    public const string Connection = "connection";

    /// <summary>An account invitation could not be accepted with the provider.</summary>
    public const string Invitation = "invitation";

    /// <summary>An account would be created on first sign-in, but the workspace has no free seats.</summary>
    public const string Seats = "seats";

    /// <summary>An account would be created on first sign-in, but the provider doesn't prove the email address.</summary>
    public const string UnprovenEmail = "email";

    /// <summary>An account with this email already exists; it has to connect the provider itself.</summary>
    public const string ExistingAccount = "account";

    public static bool IsAutoJoinError(string? code)
    {
        return code is Seats or UnprovenEmail or ExistingAccount;
    }
}
