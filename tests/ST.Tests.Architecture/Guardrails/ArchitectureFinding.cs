namespace ST.Tests.Architecture.Guardrails;

/// <summary>One occurrence of a rule violation. The line is informational and not part of the identity.</summary>
internal sealed record ArchitectureFinding(string Rule, string Path, string Symbol, int Line, string Detail)
{
    internal string Identity => $"{Rule}|{Path}|{Symbol}|{Detail}";
}
