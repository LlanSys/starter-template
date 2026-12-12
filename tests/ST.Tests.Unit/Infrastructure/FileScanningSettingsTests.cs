using Microsoft.Extensions.Configuration;
using ST.Infrastructure.Configuration;

namespace ST.Tests.Unit.Infrastructure;

public sealed class FileScanningSettingsTests
{
    [Theory]
    [InlineData("Provider")]
    [InlineData("Host")]
    [InlineData("Port")]
    [InlineData("UseTls")]
    [InlineData("TimeoutSeconds")]
    [InlineData("MaxDefinitionsAgeHours")]
    public void ScannerKeysLeftInTheKycSectionAreDetected(string key)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"KycDocumentSafety:{key}"] = "value"
        }).Build();

        Assert.True(FileScanningSettings.HasLegacyKycKeys(configuration));
    }

    [Fact]
    public void QueueKeysInTheKycSectionAreNotLegacy()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["KycDocumentSafety:LeaseSeconds"] = "180",
            ["KycDocumentSafety:PollSeconds"] = "5",
            ["KycDocumentSafety:BatchSize"] = "10",
            ["KycDocumentSafety:MaxAttempts"] = "5",
            ["FileScanning:Host"] = "clamav",
            ["FileScanning:Port"] = "3310"
        }).Build();

        Assert.False(FileScanningSettings.HasLegacyKycKeys(configuration));
    }

    [Theory]
    [InlineData("ClamAv", true)]
    [InlineData("clamav", true)]
    [InlineData("Defender", false)]
    [InlineData("", false)]
    public void OnlyClamAvIsSupported(string value, bool supported)
    {
        Assert.Equal(supported, FileScanningSettings.TryParseProvider(value, out _));
    }

    [Fact]
    public void TheApiSettingsDeclareTheSharedScannerAndOnlyQueueKeysForKyc()
    {
        var path = Path.Combine(RepositoryRoot(), "src", "Backend", "Api", "ST.Api", "appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(path).Build();

        Assert.False(FileScanningSettings.HasLegacyKycKeys(configuration));
        Assert.Equal("ClamAv", configuration["FileScanning:Provider"]);
        Assert.NotNull(configuration["FileScanning:Host"]);
        Assert.NotNull(configuration["KycDocumentSafety:LeaseSeconds"]);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
