namespace ST.Application.Contracts.Interfaces.Common;

/// <summary>
/// The outcome of one scan: the verdict, the engine and definitions that produced it, and a stable reason code
/// (clean, unsafe-content, unscannable-content, scanner-unavailable, definitions-unavailable, definitions-changed).
/// </summary>
public sealed record FileScanResult(
    FileScanVerdict Verdict, string Engine, string Definitions, DateTimeOffset? DefinitionsAt,
    string ReasonCode);
