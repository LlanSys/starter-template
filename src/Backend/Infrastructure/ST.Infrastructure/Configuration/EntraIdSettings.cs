namespace ST.Infrastructure.Configuration;

/// <summary>
/// One multi-tenant Microsoft Entra app registration per deployment. People from any organization can authenticate;
/// each workspace then allows only its bound directories (see docs/architecture/multi-tenant-external-sign-in.md).
/// </summary>
public sealed class EntraIdSettings
{
    public const string SectionName = "EntraId";

    /// <summary>Work and school accounts from any Microsoft Entra directory, through the v2 endpoint.</summary>
    public const string Authority = "https://login.microsoftonline.com/organizations/v2.0";

    public bool Enabled { get; set; }
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string CallbackPath { get; set; } = "/signin-oidc";
}
