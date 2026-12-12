using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;

namespace ST.Infrastructure.Configuration;

/// <summary>
/// The malware scanner shared by every upload that must be scanned (KYC evidence and product features).
/// ClamAV (clamd over TCP, optionally TLS) is the supported provider.
/// </summary>
public sealed class FileScanningSettings
{
    public const string SectionName = "FileScanning";

    /// <summary>
    /// Scanner keys that lived in the <c>KycDocumentSafety</c> section before the scanner became shared.
    /// Startup refuses them so a stale value is never silently ignored.
    /// </summary>
    private static readonly string[] LegacyKycKeys =
        ["Provider", "Host", "Port", "UseTls", "TimeoutSeconds", "MaxDefinitionsAgeHours"];

    internal const string LegacyKycKeysMessage =
        "Scanner settings moved from KycDocumentSafety to FileScanning. Rename KycDocumentSafety:Provider, Host, Port, "
        + "UseTls, TimeoutSeconds and MaxDefinitionsAgeHours to FileScanning:<same name> (environment variables "
        + "FileScanning__<name>) and remove the old keys.";

    public string Provider { get; init; } = "ClamAv";

    [Required]
    public string Host { get; init; } = "localhost";

    [Range(1, 65535)]
    public int Port { get; init; } = 13315;

    public bool UseTls
    {
        get; init;
    }

    [Range(5, 120)]
    public int TimeoutSeconds { get; init; } = 30;

    [Range(1, 168)]
    public int MaxDefinitionsAgeHours { get; init; } = 72;

    internal static bool HasLegacyKycKeys(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return LegacyKycKeys.Any(key => configuration[$"{KycDocumentSafetySettings.SectionName}:{key}"] is not null);
    }

    internal static bool TryParseProvider(string? value, out FileScanningProvider provider)
    {
        return Enum.TryParse(value, ignoreCase: true, out provider) && Enum.IsDefined(provider);
    }
}
