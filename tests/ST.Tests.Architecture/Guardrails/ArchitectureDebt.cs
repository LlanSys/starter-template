using System.Text.Json;
using FluentAssertions;

namespace ST.Tests.Architecture.Guardrails;

/// <summary>
/// The debt register: exact, reviewed occurrences of source rule violations. It may shrink and never grows (the
/// CI script scripts/check-architecture-debt.ps1 compares it with the pull request base). An entry that no longer
/// occurs is stale and fails until it is removed.
/// </summary>
internal static class ArchitectureDebt
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    internal static string RegisterPath => Path.Combine(AssemblyReferences.RepoRoot, "docs", "architecture", "architecture-debt.json");

    internal static DebtEntry[] Read() => Parse(File.ReadAllText(RegisterPath));

    internal static DebtEntry[] Parse(string json) => JsonSerializer.Deserialize<DebtEntry[]>(json, JsonOptions) ?? [];

    /// <summary>Why an entry is not acceptable, or an empty list when every entry is well formed.</summary>
    internal static IReadOnlyList<string> Validate(IReadOnlyCollection<DebtEntry> entries, IReadOnlyCollection<string> knownRules)
    {
        var problems = new List<string>();

        foreach (var duplicate in entries.GroupBy(e => e.Identity, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            problems.Add("Duplicate entry: " + duplicate.Key);
        }

        foreach (var entry in entries)
        {
            if (!knownRules.Contains(entry.Rule, StringComparer.Ordinal))
            {
                problems.Add($"Unknown rule {entry.Rule}: an unknown rule would become an unenforced allowance.");
            }

            var path = entry.Path ?? string.Empty;

            if (!(path.StartsWith("src/", StringComparison.Ordinal) || path.StartsWith("tests/", StringComparison.Ordinal)) ||
                path.Contains("..", StringComparison.Ordinal) || path.Contains('*') || path.Contains('\\'))
            {
                problems.Add($"{entry.Identity}: the path must be an exact portable repository path under src/ or tests/.");
            }

            if (string.IsNullOrWhiteSpace(entry.Symbol) || string.IsNullOrWhiteSpace(entry.Detail))
            {
                problems.Add($"{entry.Identity}: symbol and detail are required.");
            }

            if (string.IsNullOrWhiteSpace(entry.Reason) || string.IsNullOrWhiteSpace(entry.Owner))
            {
                problems.Add($"{entry.Identity}: a reason and an owner are required.");
            }
        }

        return problems;
    }

    internal static void AssertKnown(string rule, IEnumerable<ArchitectureFinding> observed)
    {
        var actual = observed.OrderBy(f => f.Identity, StringComparer.Ordinal).ToArray();
        var artifactDirectory = Path.Combine(AssemblyReferences.RepoRoot, "artifacts", "architecture-inventory");
        Directory.CreateDirectory(artifactDirectory);
        File.WriteAllText(Path.Combine(artifactDirectory, rule + ".json"), JsonSerializer.Serialize(actual, JsonOptions));

        var baseline = Read().Where(e => string.Equals(e.Rule, rule, StringComparison.Ordinal))
            .Select(e => new ArchitectureFinding(e.Rule, e.Path, e.Symbol, 0, e.Detail));
        var delta = Compare(actual, baseline);

        delta.Added.Should().BeEmpty("new architecture drift is forbidden; fix the code rather than expand the register. Found: {0}",
            string.Join(Environment.NewLine, delta.Added.Select(f => f.ToString())));
        delta.Stale.Should().BeEmpty("remove resolved entries from the register. Found: {0}",
            string.Join(Environment.NewLine, delta.Stale.Select(f => f.ToString())));
    }

    internal static (ArchitectureFinding[] Added, ArchitectureFinding[] Stale) Compare(
        IEnumerable<ArchitectureFinding> actual, IEnumerable<ArchitectureFinding> baseline)
    {
        var current = actual.ToDictionary(f => f.Identity, StringComparer.Ordinal);
        var previous = baseline.ToDictionary(f => f.Identity, StringComparer.Ordinal);

        return (current.Values.Where(f => !previous.ContainsKey(f.Identity)).ToArray(),
            previous.Values.Where(f => !current.ContainsKey(f.Identity)).ToArray());
    }
}
