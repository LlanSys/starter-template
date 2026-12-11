using MassTransit;
// <db:SqlServer>
using Microsoft.Data.SqlClient;
// </db:SqlServer>
// <db:PostgreSql>
using Npgsql;
// </db:PostgreSql>
using ST.Application.Exceptions;
using ST.Domain.Exceptions;

namespace ST.Infrastructure.Messaging;

/// <summary>
/// The bus-wide in-memory retry policy, shared by every transport. Consumers that must act on the final attempt
/// (for example, to record a failed message) use <see cref="IsFinalAttempt"/> so they stay in step with the limit.
/// </summary>
public static class MessageRetryPolicy
{
    /// <summary>Retries after the first delivery attempt.</summary>
    public const int RetryLimit = 5;

    public static void Configure(IRetryConfigurator retry)
    {
        ArgumentNullException.ThrowIfNull(retry);

        retry.Exponential(
            retryLimit: RetryLimit,
            minInterval: TimeSpan.FromSeconds(2),
            maxInterval: TimeSpan.FromMinutes(2),
            intervalDelta: TimeSpan.FromSeconds(10));

        ConfigureExceptions(retry);
    }

    /// <summary>The exceptions that are retried or never retried.</summary>
    public static void ConfigureExceptions(IRetryConfigurator retry)
    {
        ArgumentNullException.ThrowIfNull(retry);

        retry.Handle<EmailServiceException>();
        retry.Handle<TimeoutException>();
        retry.Handle<HttpRequestException>();
        // <db:SqlServer>
        retry.Handle<SqlException>();
        // </db:SqlServer>
        // <db:PostgreSql>
        retry.Handle<NpgsqlException>(exception => exception.IsTransient);
        // </db:PostgreSql>

        retry.Ignore<ArgumentException>();
        retry.Ignore<InvalidEmailAddressException>();
        retry.Ignore<DomainException>();
    }

    /// <summary>
    /// The current attempt is the last one the retry policy will make for this message. The bus retries in memory,
    /// so the attempt lives on the retry context (0 on first delivery, n on the nth retry), not in a
    /// redelivery header, which this bus never sets.
    /// </summary>
    public static bool IsFinalAttempt(ConsumeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.GetRetryAttempt() >= RetryLimit;
    }
}
