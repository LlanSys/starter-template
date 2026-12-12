using System.ComponentModel.DataAnnotations;

namespace ST.Infrastructure.Configuration;

/// <summary>
/// The KYC safety queue: how scans are leased, polled, batched and retried. The scanner itself is configured in
/// <see cref="FileScanningSettings"/>; its lease must outlast one scan (TimeoutSeconds is at most 120).
/// </summary>
public sealed class KycDocumentSafetySettings
{
    public const string SectionName = "KycDocumentSafety";
    [Range(150, 600)] public int LeaseSeconds { get; init; } = 180;
    [Range(1, 30)] public int PollSeconds { get; init; } = 5;
    [Range(1, 25)] public int BatchSize { get; init; } = 10;
    [Range(1, 10)] public int MaxAttempts { get; init; } = 5;
}
