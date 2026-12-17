namespace ST.SharedKernel.Features.IAM.Users.Authorization;

/// <summary>Custom claim types the platform puts in access tokens.</summary>
public static class IamClaimTypes
{
    /// <summary>
    /// Present, with the value <c>true</c>, while <c>AppUser.RequirePasswordChange</c> is set. The API refuses every request
    /// except the ones that complete the change or leave the session until the user has chosen a new password.
    /// </summary>
    public const string PasswordChangeRequired = "pwd_change_required";
}
