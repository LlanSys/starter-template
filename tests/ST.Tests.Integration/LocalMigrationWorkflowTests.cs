using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using ST.DatabaseTools;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration;

public abstract class LocalMigrationWorkflowTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
    where TFixture : DbFixture
{
    // Stands in for a product module that a downstream application adds after its database was created.
    private static readonly ModuleContext AddedModule = new("Probe", typeof(ModuleProbeDBContext));

    [Fact]
    public async Task EnsureCreatesEveryContextInAMissingDatabase()
    {
        var target = CreateTarget("LocalRefreshFresh");
        var modules = ModuleContext.Discover(target.Provider);

        Assert.True(await EnsureAsync(target, modules));
        await AssertCurrentAsync(target, modules);
    }

    [Fact]
    public async Task EnsureAppliesPendingMigrationsAndRerunChangesNothing()
    {
        var target = CreateTarget("LocalRefreshPending");
        var modules = ModuleContext.Discover(target.Provider);
        var pending = 0;

        foreach (var module in modules)
        {
            await using var context = target.CreateContext(module, TimeProvider.System);
            var migrations = context.Database.GetMigrations().ToArray();
            await context.GetService<IMigrator>().MigrateAsync(migrations.Length > 1 ? migrations[^2] : migrations[0]);
            pending += (await context.Database.GetPendingMigrationsAsync()).Count();
        }

        Assert.NotEqual(0, pending);
        Assert.True(await EnsureAsync(target, modules));
        await AssertCurrentAsync(target, modules);
        Assert.True(await EnsureAsync(target, modules));
        await AssertCurrentAsync(target, modules);
    }

    [Fact]
    public async Task EnsureCreatesAModuleAddedAfterTheDatabase()
    {
        var target = CreateTarget("LocalRefreshNewModule");
        var platform = ModuleContext.Discover(target.Provider).Where(module => module.IsPlatform).ToArray();
        Assert.True(await EnsureAsync(target, platform));

        Assert.True(await EnsureAsync(target, [.. platform, AddedModule]));
        await AssertCurrentAsync(target, [.. platform, AddedModule]);
    }

    [Fact]
    public async Task EnsureRefusesADatabaseWithoutThePlatformHistory()
    {
        var target = CreateTarget("LocalRefreshForeign");
        await using var context = target.CreateContext(AddedModule, TimeProvider.System);
        await context.Database.MigrateAsync();

        Assert.False(await EnsureAsync(target, [.. ModuleContext.Discover(target.Provider), AddedModule]));
    }

    [Fact]
    public async Task AFailedMigrationIsNotReportedAsSuccess()
    {
        var target = CreateTarget("LocalRefreshFailure");
        var platform = ModuleContext.Discover(target.Provider).Where(module => module.IsPlatform).ToArray();
        Assert.True(await EnsureAsync(target, platform));

        // Table creation is idempotent, so a wrong table left behind fails at the index on its missing column.
        await using var context = target.CreateContext(AddedModule, TimeProvider.System);
        var table = context.GetService<ISqlGenerationHelper>().DelimitIdentifier(ModuleProbeMigration.TableName);
        var createConflict = $"CREATE TABLE {table} (Conflict int)";
        await context.Database.ExecuteSqlRawAsync(createConflict);

        await Assert.ThrowsAnyAsync<DbException>(() => EnsureAsync(target, [.. platform, AddedModule]));
        Assert.Single(await context.Database.GetPendingMigrationsAsync());
    }

    private static Task<bool> EnsureAsync(LocalDatabaseTarget target, IReadOnlyList<ModuleContext> modules)
    {
        return LocalMigrationWorkflow.RunAsync(
            target, TimeProvider.System, apply: true, createMissing: true, CancellationToken.None, modules);
    }

    private static async Task AssertCurrentAsync(LocalDatabaseTarget target, IReadOnlyList<ModuleContext> modules)
    {
        foreach (var module in modules)
        {
            await using var context = target.CreateContext(module, TimeProvider.System);
            var known = context.Database.GetMigrations().ToArray();

            Assert.NotEmpty(known);
            Assert.Equal(known, await context.Database.GetAppliedMigrationsAsync());
        }
    }

    private LocalDatabaseTarget CreateTarget(string database)
    {
        return new(TestDatabaseProvider.ProviderOf(fixture), TestDatabaseProvider.WithDatabase(fixture, database));
    }
}
