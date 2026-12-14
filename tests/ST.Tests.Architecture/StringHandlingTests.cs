using System.Text.RegularExpressions;
using FluentAssertions;

namespace ST.Tests.Architecture;

public sealed class StringHandlingTests
{
    private static readonly Regex CultureCaseChange = new(@"\.To(Lower|Upper)\(\)", RegexOptions.Compiled);

    [Fact]
    public void Source_Should_Not_Change_Case_With_The_Current_Culture()
    {
        // ToLower()/ToUpper() depend on the current culture in memory, and in a LINQ query they defeat the index and hide
        // that providers differ in whether they ignore case. Machine keys are stored normalized (for example TenantKeys,
        // with ToLowerInvariant), queries compare normalized values, and searches use the provider's case-insensitive match.
        var sourceRoot = Path.Combine(AssemblyReferences.RepoRoot, "src");

        var offenders = Directory
            .EnumerateFiles(sourceRoot, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".razor", StringComparison.Ordinal))
            .Where(path => !IsGenerated(path))
            .SelectMany(path => File.ReadLines(path)
                .Select((line, index) => (line, number: index + 1))
                .Where(item => CultureCaseChange.IsMatch(item.line))
                .Select(item => $"{Path.GetRelativePath(sourceRoot, path)}:{item.number}"))
            .ToList();

        offenders.Should().BeEmpty(
            because: "a comparison says how to compare (StringComparison.Ordinal or OrdinalIgnoreCase) and a stored key is normalized once. Found: {0}",
            string.Join(", ", offenders));
    }

    private static bool IsGenerated(string path)
    {
        var separator = Path.DirectorySeparatorChar;
        return path.Contains($"{separator}bin{separator}", StringComparison.Ordinal)
            || path.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
            || path.Contains($"{separator}Migrations{separator}", StringComparison.Ordinal);
    }
}
