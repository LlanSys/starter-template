using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace ST.Persistence.Common;

/// <summary>
/// Serializes short critical sections with a transaction-scoped database lock. The lock is released when the
/// owning transaction commits or rolls back. A holder that is not released within <see cref="TimeoutSeconds"/>
/// makes the waiter fail instead of blocking indefinitely. Resources are text such as
/// <c>ST:IAM:AccountAdmission:{tenant}</c>; two callers lock the same thing only when the text is identical.
/// </summary>
public static class TransactionLock
{
    public const int TimeoutSeconds = 10;

    // <db:PostgreSql>
    private const string PostgresTimeoutSql = "SET LOCAL lock_timeout = '10s';";
    // </db:PostgreSql>
    private const string SqliteProvider = "Microsoft.EntityFrameworkCore.Sqlite";

    /// <summary>Waits for the exclusive lock on the resource.</summary>
    public static Task AcquireAsync(DbContext context, string resource, CancellationToken ct) =>
        LockAsync(context, resource, shared: false, ct);

    /// <summary>Waits for <see cref="AcquireAsync"/> on the same resource, but not for other shared holders.</summary>
    public static Task AcquireSharedAsync(DbContext context, string resource, CancellationToken ct) =>
        LockAsync(context, resource, shared: true, ct);

    private static async Task LockAsync(DbContext context, string resource, bool shared, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(resource);

        // The in-memory-style test provider has no advisory locks and no concurrent writers.
        if (string.Equals(context.Database.ProviderName, SqliteProvider, StringComparison.Ordinal))
        {
            return;
        }

        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A transaction lock requires an owning database transaction.");
        }

        var locked = false;
        // <db:SqlServer>
        if (context.Database.IsSqlServer())
        {
            var mode = shared ? "Shared" : "Exclusive";
            var milliseconds = TimeoutSeconds * 1000;
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource={resource}, @LockMode={mode},
                    @LockOwner=N'Transaction', @LockTimeout={milliseconds};
                IF @result < 0 THROW 51000, 'Transaction lock unavailable.', 1;
                """, ct).ConfigureAwait(false);
            locked = true;
        }
        // </db:SqlServer>
        // <db:PostgreSql>
        if (context.Database.IsNpgsql())
        {
            var key = BinaryPrimitives.ReadInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(resource)));

            // SET LOCAL scopes the timeout to this transaction, so pooled connections are unaffected.
            await context.Database.ExecuteSqlRawAsync(PostgresTimeoutSql, ct).ConfigureAwait(false);
            if (shared)
            {
                await context.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock_shared({key});", ct).ConfigureAwait(false);
            }
            else
            {
                await context.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({key});", ct).ConfigureAwait(false);
            }

            locked = true;
        }
        // </db:PostgreSql>
        if (!locked)
        {
            throw new NotSupportedException("A transaction lock requires a supported database provider.");
        }
    }
}
