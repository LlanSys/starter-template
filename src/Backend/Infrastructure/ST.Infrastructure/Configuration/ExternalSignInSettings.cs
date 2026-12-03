namespace ST.Infrastructure.Configuration;

public sealed class ExternalSignInSettings
{
    public const string SectionName = "ExternalSignIn";
    public string PublicApiOrigin { get; init; } = string.Empty;
    public string[] ClientOrigins { get; init; } = [];

    /// <summary>
    /// When true, Microsoft and Google sign-in and Connect only work for people from a directory or domain bound to
    /// the workspace. Off until workspaces have bound their directories (multi-tenant sign-in, delivery step 3).
    /// </summary>
    public bool RequireDirectoryBinding { get; init; }
}
