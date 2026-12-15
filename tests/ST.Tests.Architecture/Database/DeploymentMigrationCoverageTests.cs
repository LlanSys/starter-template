using System.Text.RegularExpressions;
using FluentAssertions;
using ST.DatabaseTools;
using ST.Domain.Shared;

namespace ST.Tests.Architecture.Database;

/// <summary>
/// The deployment files name every module by hand. A module missing from one of these places would work locally and
/// then run against missing tables once deployed.
/// </summary>
[Trait("Category", "Guardrail")]
public sealed class DeploymentMigrationCoverageTests
{
    private const string AzureWorkflow = ".github/workflows/deploy-azure.yml";
    private const string NonAzureWorkflow = ".github/workflows/non-azure-deploy.yml";
    private const string StampScript = "scripts/provision-isolated-stamp.ps1";

    public static TheoryData<string> DeploymentFiles => [AzureWorkflow, NonAzureWorkflow, StampScript];

    [Theory]
    [MemberData(nameof(DeploymentFiles))]
    public void Deployment_Migrates_Every_Module(string file)
    {
        var lines = ReadLines(file);
        var problems = ModuleNames().Select(module => Describe(file, lines, module)).Where(problem => problem.Length > 0);

        string.Join(Environment.NewLine, problems).Should().BeEmpty(
            because: "every module with migrations must be deployed; copy the Shared lines and change the name");
    }

    [Theory]
    [MemberData(nameof(DeploymentFiles))]
    public void Missing_Module_Is_Reported_With_Every_Place_To_Add_It(string file)
    {
        var problem = Describe(file, ReadLines(file), "Payroll");

        problem.Should().StartWith($"Payroll is missing from {file}:");
        PlacesFor(file, "Payroll").Should().AllSatisfy(place => problem.Should().Contain(place.Description));
    }

    [Theory]
    [MemberData(nameof(DeploymentFiles))]
    public void Each_Place_Is_Checked_Separately(string file)
    {
        var lines = ReadLines(file);

        foreach (var place in PlacesFor(file, "Shared"))
        {
            var withoutPlace = lines.Where(line => !place.Pattern.IsMatch(line)).ToArray();
            withoutPlace.Length.Should().BeLessThan(lines.Length, "{0} must match a line in {1}", place.Description, file);
            Describe(file, withoutPlace, "Shared").Should().Contain(place.Description);
        }
    }

    private static string[] ModuleNames()
    {
        return DatabaseProviders.Supported
            .SelectMany(provider => ModuleContext.Discover(provider)
                .Select(module => module.ContextType.Name[..^(provider + "DBContext").Length]))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static string[] ReadLines(string file)
    {
        return File.ReadAllLines(Path.Combine(AssemblyReferences.RepoRoot, file));
    }

    private static string Describe(string file, string[] lines, string module)
    {
        var missing = PlacesFor(file, module)
            .Where(place => !lines.Any(place.Pattern.IsMatch))
            .Select(place => $"  - {place.Description}")
            .ToArray();

        return missing.Length == 0
            ? string.Empty
            : string.Join(Environment.NewLine, [$"{module} is missing from {file}:", .. missing]);
    }

    // Patterns start at the beginning of the line, so a commented-out line does not count.
    private static Place[] PlacesFor(string file, string module)
    {
        return file == StampScript ? StampPlaces(module) : WorkflowPlaces(module);
    }

    private static Place[] WorkflowPlaces(string module)
    {
        var bundle = "efbundle-" + module.ToLowerInvariant();
        var connection = $"ConnectionStrings__{module}Connection";

        return
        [
            new($"build step: export {connection}=\"$DESIGN_CONNECTION\"",
                $@"^\s*export {connection}=""\$DESIGN_CONNECTION""\s*$"),
            new($"build step: dotnet ef migrations bundle --context {module}${{PROVIDER}}DBContext -o .../{bundle}",
                $@"^\s*dotnet ef migrations bundle .*--context {module}\$\{{PROVIDER\}}DBContext .*/{bundle}(\s|$)"),
            new($"run step: export {connection}=\"$TARGET_CONNECTION_STRING\"",
                $@"^\s*export {connection}=""\$TARGET_CONNECTION_STRING""\s*$"),
            new($"run step: chmod +x .../{bundle}", $@"^\s*chmod \+x \S*/{bundle}\s*$"),
            new($"run step: run_bundle {bundle}", $@"^\s*run_bundle {bundle}\s*$")
        ];
    }

    private static Place[] StampPlaces(string module)
    {
        var connection = $"$env:ConnectionStrings__{module}Connection";
        var escapedConnection = Regex.Escape(connection);
        List<Place> places =
        [
            new($"connection set before the migrations: {connection}", $@"^\s*{escapedConnection} = \$(?!null)"),
            new($"connection cleared in the finally block: {connection} = $null", $@"^\s*{escapedConnection} = \$null\s*$")
        ];

        // A stamp keeps using the central control plane database, which the main deployment migrates.
        if (module != "ControlPlane")
        {
            places.Add(new($"migration list: \"{module}${{provider}}DBContext\" in the foreach",
                $@"^\s*foreach \(\$context in @\(.*""{module}\$\{{provider\}}DBContext"""));
        }

        return [.. places];
    }

    private sealed record Place(string Description, Regex Pattern)
    {
        public Place(string description, string pattern)
            : this(description, new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
        {
        }
    }
}
