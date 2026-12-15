using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace ST.DatabaseTools;

internal static class LocalMigrationWorkflow
{
    public static async Task<bool> RunAsync(
        LocalDatabaseTarget target,
        TimeProvider clock,
        bool apply,
        bool createMissing,
        CancellationToken cancellationToken,
        IReadOnlyList<ModuleContext>? modules = null)
    {
        modules ??= ModuleContext.Discover(target.Provider);
        var contexts = new List<(ModuleContext Module, DbContext Context)>();

        try
        {
            foreach (var module in modules)
            {
                contexts.Add((module, target.CreateContext(module, clock)));
            }

            return await RunAsync(contexts, apply, createMissing, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            foreach (var (_, context) in contexts)
            {
                await context.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task<bool> RunAsync(
        List<(ModuleContext Module, DbContext Context)> contexts,
        bool apply,
        bool createMissing,
        CancellationToken cancellationToken)
    {
        var database = contexts[0].Context;
        var connection = database.Database.GetDbConnection();
        Console.WriteLine($"Local database '{connection.Database}' on '{connection.DataSource}'.");

        var databaseCreator = database.GetService<IRelationalDatabaseCreator>();
        var databaseExists = await databaseCreator.ExistsAsync(cancellationToken).ConfigureAwait(false);

        // A missing database, or one with no migration history in any context, gets the fresh baseline in the
        // documented ControlPlane, IAM, Shared order, then the other modules. A partial or foreign history still goes
        // through the checks below.
        if (createMissing && (!databaseExists || await HasNoAppliedMigrationsAsync(contexts, cancellationToken).ConfigureAwait(false)))
        {
            Console.WriteLine("Creating the local database from this checkout's migration baseline.");

            foreach (var (_, context) in contexts)
            {
                Console.WriteLine($"Applying migrations for {context.GetType().Name}.");
                await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            }

            var created = await ReportAsync(contexts, cancellationToken).ConfigureAwait(false);
            return created is { Count: 0 };
        }

        if (!databaseExists)
        {
            throw new LocalDatabaseOperationException("The local database is missing. Use the documented fresh database setup.");
        }
        var pendingContexts = await ReportAsync(contexts, cancellationToken).ConfigureAwait(false);

        if (pendingContexts is null)
        {
            return false;
        }

        if (!apply || pendingContexts.Count == 0)
        {
            return true;
        }

        foreach (var context in pendingContexts)
        {
            Console.WriteLine($"Applying migrations for {context.GetType().Name}.");
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }

        var remaining = await ReportAsync(contexts, cancellationToken).ConfigureAwait(false);
        return remaining is { Count: 0 };
    }

    private static async Task<bool> HasNoAppliedMigrationsAsync(
        List<(ModuleContext Module, DbContext Context)> contexts,
        CancellationToken cancellationToken)
    {
        foreach (var (_, context) in contexts)
        {
            var applied = await context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);

            if (applied.Any())
            {
                return false;
            }
        }

        return true;
    }

    private static async Task<List<DbContext>?> ReportAsync(
        List<(ModuleContext Module, DbContext Context)> contexts,
        CancellationToken cancellationToken)
    {
        var valid = true;
        var pendingContexts = new List<DbContext>();

        foreach (var (module, context) in contexts)
        {
            var pending = await CheckContextAsync(module, context, cancellationToken).ConfigureAwait(false);

            if (pending is null)
            {
                valid = false;
            }
            else if (pending.Length > 0)
            {
                pendingContexts.Add(context);
            }
        }

        return valid ? pendingContexts : null;
    }

    private static async Task<string[]?> CheckContextAsync(
        ModuleContext module,
        DbContext context,
        CancellationToken cancellationToken)
    {
        var name = context.GetType().Name;
        var known = context.Database.GetMigrations().ToArray();
        var applied = (await context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false))
            .ToHashSet(StringComparer.Ordinal);

        // A module added after this database was created has no history yet, so its whole baseline is pending.
        // The platform contexts must already be present; otherwise this is not a StarterTemplate database.
        var isNewModule = !module.IsPlatform && applied.Count == 0;

        if (known.Length == 0 || (!isNewModule && !applied.Contains(known[0])))
        {
            Console.Error.WriteLine($"{name}: this checkout's initial migration is missing from the local history. Verify the target and use the documented fresh setup for a new database.");
            return null;
        }

        var unknown = applied.Except(known, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        if (unknown.Length > 0)
        {
            Console.Error.WriteLine($"{name}: migrations absent from this checkout: {string.Join(", ", unknown)}.");
            return null;
        }

        var firstGap = known.Take(applied.Count).FirstOrDefault(migration => !applied.Contains(migration));

        if (firstGap is not null)
        {
            Console.Error.WriteLine($"{name}: the history skips '{firstGap}' before a later applied migration.");
            return null;
        }

        if (context.GetService<IMigrationsAssembly>().ModelSnapshot is null || context.Database.HasPendingModelChanges())
        {
            Console.Error.WriteLine($"{name}: the model differs from its migration snapshot. Scaffold and review migrations for both providers.");
            return null;
        }

        var pending = known.Skip(applied.Count).ToArray();
        Console.WriteLine($"{name}: {pending.Length} pending migrations.");

        foreach (var migration in pending)
        {
            Console.WriteLine($"  {migration}");
        }

        return pending;
    }
}
