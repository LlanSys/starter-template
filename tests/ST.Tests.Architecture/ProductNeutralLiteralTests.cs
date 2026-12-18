using System.Text.RegularExpressions;
using Xunit;

namespace ST.Tests.Architecture;

/// <summary>
/// rename-template.ps1 rewrites product names and the namespace prefix only in known technical forms, so a literal such as
/// <c>urn:st:problem:</c> would survive a rename with the template's initials. Wire-visible identifiers name no product.
/// </summary>
public sealed partial class ProductNeutralLiteralTests
{
    [GeneratedRegex(@"""[^""\r\n]*\burn:[A-Za-z]{1,3}:", RegexOptions.CultureInvariant)]
    private static partial Regex InitialsUrnLiteral();

    [Fact]
    public void WireIdentifiersCarryNoProductInitials()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "AGENTS.md")))
        {
            root = Path.GetDirectoryName(root);
        }

        Assert.NotNull(root);
        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
                     .Where(path => (path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".razor", StringComparison.Ordinal))
                         && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                         && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            var lines = File.ReadAllLines(file);
            for (var index = 0; index < lines.Length; index++)
            {
                if (InitialsUrnLiteral().IsMatch(lines[index]))
                {
                    violations.Add($"{Path.GetRelativePath(root, file)}:{index + 1}: {lines[index].Trim()}");
                }
            }
        }

        Assert.True(violations.Count == 0, "Use a product-neutral URN such as 'urn:problem:'.\n" + string.Join('\n', violations));
    }
}
