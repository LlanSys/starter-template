using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace ST.Persistence.Common;

/// <summary>
/// Decides whether EF Core may log SQL parameter values. Parameter values include national IDs, phone numbers,
/// e-mail addresses and authenticator secrets, so logging them needs an explicit local opt-in and is never
/// honoured outside Development (Staging carries realistic data and ships logs to shared sinks).
/// </summary>
public static class SensitiveDataLogging
{
    public const string ConfigurationKey = "Persistence:EnableSensitiveDataLogging";

    public static bool IsEnabled(IConfiguration configuration, IHostEnvironment? environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return environment?.IsDevelopment() == true && configuration.GetValue<bool>(ConfigurationKey);
    }
}
