using ST.Persistence.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using NSubstitute;

namespace ST.Tests.Unit.Persistence;

public class SensitiveDataLoggingTests
{
    [Theory]
    [InlineData("Development", null, false)]
    [InlineData("Development", "false", false)]
    [InlineData("Development", "true", true)]
    [InlineData("Staging", "true", false)]
    [InlineData("Production", "true", false)]
    public void Parameter_values_are_logged_only_on_an_explicit_development_opt_in(string environmentName, string? setting, bool expected)
    {
        var values = new Dictionary<string, string?>();
        if (setting is not null)
        {
            values[SensitiveDataLogging.ConfigurationKey] = setting;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(environmentName);

        Assert.Equal(expected, SensitiveDataLogging.IsEnabled(configuration, environment));
    }

    [Fact]
    public void A_missing_environment_never_enables_it()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [SensitiveDataLogging.ConfigurationKey] = "true" })
            .Build();

        Assert.False(SensitiveDataLogging.IsEnabled(configuration, null));
    }
}
