namespace ST.UI.Blazor.Features.IAM.ExternalSignIn;

/// <summary>
/// The message shown after a directory link is used. The API sends only an outcome code, never directory details;
/// unknown codes are treated as a failure.
/// </summary>
public sealed record SignInBindingOutcome(bool Succeeded, string Title, string Detail, string Next)
{
    public static SignInBindingOutcome Describe(string? result)
    {
        return result switch
        {
            "connected" => new SignInBindingOutcome(true, "Directory connected",
                "People from this directory can now be allowed to sign in to the workspace.",
                "Your workspace administrator can see it under Admin Center → Sign-In Directories."),
            "taken" => new SignInBindingOutcome(false, "Already connected elsewhere",
                "This directory is already connected to another workspace.",
                "Contact support if it belongs to this workspace."),
            "consent" => new SignInBindingOutcome(false, "Approval not granted",
                "Your organization's administrator needs to approve access first.",
                "Ask them to open the same link and approve it."),
            "directory" => new SignInBindingOutcome(false, "Use a work account",
                "That account doesn't belong to a company directory or verified Google Workspace domain.",
                "Open the link again and sign in with your organization's work account."),
            "invalid" => new SignInBindingOutcome(false, "Link not valid",
                "This link has expired, was already used or isn't valid.",
                "Ask your workspace administrator for a new link."),
            _ => new SignInBindingOutcome(false, "Directory not connected",
                "The directory could not be connected.",
                "Ask your workspace administrator for a new link.")
        };
    }
}
