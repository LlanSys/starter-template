namespace ST.Domain.Features.IAM.ExternalSignIn.Enums;

/// <summary>
/// What happens when someone from a bound directory signs in without an account in the workspace.
/// </summary>
public enum SignInAccountCreation
{
    /// <summary>They must already have an account, through an invitation or Connect. The default.</summary>
    InviteOnly = 0,

    /// <summary>
    /// An account is created through normal admission with the binding's role. Designed for, not yet delivered.
    /// </summary>
    AutoJoin = 1
}
