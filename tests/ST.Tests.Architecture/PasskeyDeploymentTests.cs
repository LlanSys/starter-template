using FluentAssertions;

namespace ST.Tests.Architecture;

/// <summary>
/// The API refuses to start without a passkey domain and origin, so every file that configures a deployed or
/// containerized API must set both.
/// </summary>
[Trait("Category", "Guardrail")]
public sealed class PasskeyDeploymentTests
{
    [Theory]
    [InlineData("ops/azure/modules/appservice.bicep")]
    [InlineData("ops/azure/modules/containerapps.bicep")]
    [InlineData("ops/local/docker-compose.apps.yml")]
    [InlineData("scripts/provision-isolated-stamp.ps1")]
    public void ApiDeploymentSetsThePasskeyDomainAndOrigin(string file)
    {
        AssertSetsPasskeys(Path.Combine(AssemblyReferences.RepoRoot, file));
    }

    // A clone keeps only the spec of its chosen database provider, so the specs are found rather than named.
    [Fact]
    public void EveryDigitalOceanSpecSetsThePasskeyDomainAndOrigin()
    {
        var specs = Directory.GetFiles(Path.Combine(AssemblyReferences.RepoRoot, "ops", "digitalocean"), "app*.yaml");

        specs.Should().NotBeEmpty();
        foreach (var spec in specs)
        {
            AssertSetsPasskeys(spec);
        }
    }

    // The compiled template is easy to forget after a Bicep change. Clones do not carry it.
    [Fact]
    public void TheCompiledAzureTemplateSetsThePasskeyDomainAndOriginForBothHostingTargets()
    {
        var compiled = Path.Combine(AssemblyReferences.RepoRoot, "ops", "azure", "main.json");
        if (!File.Exists(compiled))
        {
            return;
        }

        var text = File.ReadAllText(compiled);
        text.Split("Passkeys__ServerDomain").Should().HaveCount(3, "App Service and Container Apps each set it once");
        text.Split("Passkeys__Origins__0").Should().HaveCount(3, "App Service and Container Apps each set it once");
    }

    private static void AssertSetsPasskeys(string path)
    {
        var text = File.ReadAllText(path);

        text.Should().Contain("Passkeys__ServerDomain", "{0} configures the API", path);
        text.Should().Contain("Passkeys__Origins__0", "{0} configures the API", path);
    }
}
