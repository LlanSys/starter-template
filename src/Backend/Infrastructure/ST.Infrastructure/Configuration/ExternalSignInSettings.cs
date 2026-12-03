namespace ST.Infrastructure.Configuration;

public sealed class ExternalSignInSettings
{
    public const string SectionName = "ExternalSignIn";
    public string PublicApiOrigin { get; init; } = string.Empty;
    public string[] ClientOrigins { get; init; } = [];

    /// <summary>
    /// Microsoft and Google sign-in and Connect only work for people from a directory or domain bound to the
    /// workspace. On by default; an environment may turn it off only while its workspaces bind their directories.
    /// </summary>
    public bool RequireDirectoryBinding { get; init; } = true;
}
