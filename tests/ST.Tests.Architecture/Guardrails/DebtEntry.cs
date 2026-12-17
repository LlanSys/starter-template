namespace ST.Tests.Architecture.Guardrails;

/// <summary>A known violation in docs/architecture/architecture-debt.json: the occurrence, why it stays, and who removes it.</summary>
internal sealed record DebtEntry(string Rule, string Path, string Symbol, string Detail, string Reason, string Owner)
{
    internal string Identity => $"{Rule}|{Path}|{Symbol}|{Detail}";
}
