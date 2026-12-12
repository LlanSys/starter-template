namespace ST.Application.Contracts.Interfaces.Common;

public enum FileScanVerdict
{
    /// <summary>The scanner explicitly reported the content clean with fresh, unchanged definitions.</summary>
    Clean,

    /// <summary>The scanner found malicious content.</summary>
    Unsafe,

    /// <summary>The content cannot be scanned safely, for example encrypted or over the scanner's limits.</summary>
    Blocked,

    /// <summary>No trustworthy verdict was produced. Retry later; never treat as clean.</summary>
    Unavailable
}
