namespace ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;

/// <summary>
/// A passkey only works on the relying-party domain it was registered for (Passkeys:ServerDomain). Moving the web app
/// to another host, such as from localhost to a per-app *.localhost name, leaves earlier passkeys unusable.
/// </summary>
internal static class PasskeyRelyingParty
{
    internal static string? Normalize(string? domain)
    {
        return string.IsNullOrWhiteSpace(domain) ? null : domain.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// A credential is usable only when it records the configured domain. One with no recorded domain predates
    /// recording, so it cannot be shown to work here.
    /// </summary>
    internal static bool IsUsableAt(string? recordedDomain, string? configuredDomain)
    {
        var recorded = Normalize(recordedDomain);
        var configured = Normalize(configuredDomain);
        return recorded is not null && configured is not null
            && string.Equals(recorded, configured, StringComparison.OrdinalIgnoreCase);
    }
}
