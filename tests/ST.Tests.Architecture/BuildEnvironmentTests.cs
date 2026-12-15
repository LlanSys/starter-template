using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;

namespace ST.Tests.Architecture;

public sealed class BuildEnvironmentTests
{
    private static readonly string[] BuildFilePatterns = ["*.csproj", "*.props", "*.targets"];

    private static readonly string[] ProjectFolders = ["src", "tests", "tools"];

    // Matches a command that lists every variable: "set", "env", "printenv" or "export -p" with no argument, and
    // PowerShell's "env:" drive listing. Setting one variable ("set NAME=value", "env NAME=value tool") does not match.
    private static readonly Regex EnvironmentListing = new(
        @"(?:^|[&|;(\r\n]|/c\s+""?)\s*(?:set|env|printenv|export(?:\s+-p)?)\s*(?:$|[>|&;)""\r\n])"
            + @"|\b(?:Get-ChildItem|gci|dir|ls)\s+env:",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [Fact]
    public void Build_Files_Should_Not_List_The_Process_Environment()
    {
        // The environment of a build holds tokens and credentials, so no build step may write it to a file or a log.
        var root = AssemblyReferences.RepoRoot;

        var offenders = BuildFiles(root)
            .Where(path => Commands(path).Any(EnvironmentListing.IsMatch))
            .Select(path => Path.GetRelativePath(root, path))
            .ToList();

        offenders.Should().BeEmpty(
            because: "a build must not write the process environment, tokens included, to disk or to its log");
    }

    [Theory]
    [InlineData("set > ef_env.txt", true)]
    [InlineData("cmd /c set > ef_env.txt", true)]
    [InlineData("echo start && printenv >> build.log", true)]
    [InlineData("env | sort > env.txt", true)]
    [InlineData("pwsh -Command Get-ChildItem env: | Out-File env.txt", true)]
    [InlineData("set CI=true && dotnet tool restore", false)]
    [InlineData("env CI=true dotnet tool restore", false)]
    [InlineData("dotnet husky install", false)]
    public void Environment_Listing_Is_Recognised(string command, bool expected)
    {
        EnvironmentListing.IsMatch(command).Should().Be(expected);
    }

    private static IEnumerable<string> BuildFiles(string root)
    {
        var projectFolders = ProjectFolders
            .Select(folder => Path.Combine(root, folder))
            .Where(Directory.Exists);

        return BuildFilePatterns.SelectMany(pattern => Directory
            .EnumerateFiles(root, pattern, SearchOption.TopDirectoryOnly)
            .Concat(projectFolders.SelectMany(folder =>
                Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories)))
            .Where(path => !IsBuildOutput(path)));
    }

    private static IEnumerable<string> Commands(string path)
    {
        return XDocument.Load(path)
            .Descendants()
            .Select(element => element.Name.LocalName switch
            {
                "Exec" => (string?)element.Attribute("Command"),
                "PreBuildEvent" or "PostBuildEvent" => element.Value,
                _ => null
            })
            .OfType<string>();
    }

    private static bool IsBuildOutput(string path)
    {
        var separator = Path.DirectorySeparatorChar;
        return path.Contains($"{separator}bin{separator}", StringComparison.Ordinal)
            || path.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
            || path.Contains($"{separator}node_modules{separator}", StringComparison.Ordinal);
    }
}
