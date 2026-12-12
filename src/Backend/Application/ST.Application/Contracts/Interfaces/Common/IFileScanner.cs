namespace ST.Application.Contracts.Interfaces.Common;

/// <summary>
/// Malware scanning for uploaded files. Only <see cref="FileScanVerdict.Clean"/> clears a file;
/// <see cref="FileScanVerdict.Unavailable"/> means try again later and never means clean.
/// </summary>
public interface IFileScanner
{
    /// <summary>Scans <paramref name="content"/>, refusing to stream more than <paramref name="maxBytes"/>.</summary>
    Task<FileScanResult> ScanAsync(Stream content, long maxBytes, CancellationToken cancellationToken);
}
