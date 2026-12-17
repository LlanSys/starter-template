using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Persistence.Common;
using ST.Persistence.Features.IAM.DataContext;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.Features.IAM;

/// <summary>Row-version and unique-index conflicts, and transaction locks, against the real provider.</summary>
public abstract class WriteConflictProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture> where TFixture : DbFixture
{
    private static readonly IWriteConflicts Conflicts = new DatabaseWriteConflicts();

    [Fact]
    public async Task ARowVersionRaceIsAConflictAndAnUnrelatedFailureIsNot()
    {
        var tenant = Guid.CreateVersion7();
        var connection = await CreateDatabaseAsync(tenant);
        var seed = User(tenant, "race");
        await using (var db = Context(connection, tenant))
        {
            db.Users.Add(seed);
            await db.SaveChangesAsync();
        }

        await using var first = Context(connection, tenant);
        await using var second = Context(connection, tenant);
        var winner = await first.Users.SingleAsync(u => u.Id == seed.Id);
        var loser = await second.Users.SingleAsync(u => u.Id == seed.Id);
        winner.PhoneNumber = "+254700000001";
        loser.PhoneNumber = "+254700000002";
        await first.SaveChangesAsync();

        var raised = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        Assert.True(Conflicts.IsConflict(raised));
        Assert.False(Conflicts.IsConflict(new InvalidOperationException("not a write conflict")));
    }

    [Fact]
    public async Task ADuplicateUniqueValueIsAConflict()
    {
        var tenant = Guid.CreateVersion7();
        var connection = await CreateDatabaseAsync(tenant);
        await using (var db = Context(connection, tenant))
        {
            db.Users.Add(User(tenant, "same-name"));
            await db.SaveChangesAsync();
        }

        await using var duplicate = Context(connection, tenant);
        duplicate.Users.Add(User(tenant, "same-name"));

        var raised = await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync());
        Assert.True(Conflicts.IsConflict(raised));
    }

    [Fact]
    public async Task ALockWaitsForTheHolderAndOtherResourcesAreNotBlocked()
    {
        var tenant = Guid.CreateVersion7();
        var connection = await CreateDatabaseAsync(tenant);
        var resource = $"ST:Test:{Guid.CreateVersion7():N}";
        await using var holder = Context(connection, tenant);
        await using var waiter = Context(connection, tenant);
        await using var holderTransaction = await holder.Database.BeginTransactionAsync();
        await using var waiterTransaction = await waiter.Database.BeginTransactionAsync();
        await TransactionLock.AcquireAsync(holder, resource, default);

        await TransactionLock.AcquireAsync(waiter, $"{resource}:other", default);
        var waiting = TransactionLock.AcquireAsync(waiter, resource, default);
        await Task.Delay(750);
        Assert.False(waiting.IsCompleted);

        await holderTransaction.CommitAsync();
        await waiting.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ASharedLockDoesNotBlockSharedHoldersButBlocksTheExclusiveOne()
    {
        var tenant = Guid.CreateVersion7();
        var connection = await CreateDatabaseAsync(tenant);
        var resource = $"ST:Test:{Guid.CreateVersion7():N}";
        await using var firstReader = Context(connection, tenant);
        await using var secondReader = Context(connection, tenant);
        await using var writer = Context(connection, tenant);
        await using var firstTransaction = await firstReader.Database.BeginTransactionAsync();
        await using var secondTransaction = await secondReader.Database.BeginTransactionAsync();
        await using var writerTransaction = await writer.Database.BeginTransactionAsync();

        await TransactionLock.AcquireSharedAsync(firstReader, resource, default);
        await TransactionLock.AcquireSharedAsync(secondReader, resource, default);
        var exclusive = TransactionLock.AcquireAsync(writer, resource, default);
        await Task.Delay(750);
        Assert.False(exclusive.IsCompleted);

        await firstTransaction.CommitAsync();
        await secondTransaction.CommitAsync();
        await exclusive.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ALockThatIsNotReleasedInTimeFailsInsteadOfBlockingForever()
    {
        var tenant = Guid.CreateVersion7();
        var connection = await CreateDatabaseAsync(tenant);
        var resource = $"ST:Test:{Guid.CreateVersion7():N}";
        await using var holder = Context(connection, tenant);
        await using var waiter = Context(connection, tenant);
        await using var holderTransaction = await holder.Database.BeginTransactionAsync();
        await using var waiterTransaction = await waiter.Database.BeginTransactionAsync();
        await TransactionLock.AcquireAsync(holder, resource, default);

        var started = DateTimeOffset.UtcNow;
        await Assert.ThrowsAnyAsync<DbException>(() => TransactionLock.AcquireAsync(waiter, resource, default));

        var waited = DateTimeOffset.UtcNow - started;
        Assert.InRange(waited, TimeSpan.FromSeconds(TransactionLock.TimeoutSeconds - 2), TimeSpan.FromSeconds(TransactionLock.TimeoutSeconds + 15));
    }

    [Fact]
    public async Task ALockWithoutAnOwningTransactionIsRefused()
    {
        var tenant = Guid.CreateVersion7();
        var connection = await CreateDatabaseAsync(tenant);
        await using var db = Context(connection, tenant);

        await Assert.ThrowsAsync<InvalidOperationException>(() => TransactionLock.AcquireAsync(db, "ST:Test:none", default));
    }

    private async Task<string> CreateDatabaseAsync(Guid tenant)
    {
        var connection = TestDatabaseProvider.WithDatabase(fixture, $"WriteConflict_{Guid.CreateVersion7():N}");
        await using var db = Context(connection, tenant);
        await db.Database.MigrateAsync();
        return connection;
    }

    private IamDBContext Context(string connection, Guid tenant)
    {
        // <db:PostgreSql>
        if (fixture is PostgreSqlDbFixture)
        {
            return new IamPostgreSqlDBContext(new DbContextOptionsBuilder<IamPostgreSqlDBContext>().UseNpgsql(connection).Options, TimeProvider.System, new TenantScope(tenant));
        }
        // </db:PostgreSql>
        // <db:SqlServer>
        if (fixture is MsSqlDbFixture)
        {
            return new IamSqlServerDBContext(new DbContextOptionsBuilder<IamSqlServerDBContext>().UseSqlServer(connection).Options, TimeProvider.System, new TenantScope(tenant));
        }
        // </db:SqlServer>
        throw TestDatabaseProvider.Unsupported(fixture);
    }

    private static AppUser User(Guid tenant, string name)
    {
        var user = AppUser.CreateSystemUser(TimeProvider.System.GetUtcNow(), tenant, name, $"{name}@example.test", "conflict-test");
        user.NormalizedUserName = name.ToUpperInvariant();
        user.NormalizedEmail = user.Email!.ToUpperInvariant();
        return user;
    }

    private sealed class TenantScope(Guid id) : ICurrentTenantProvider
    {
        public Guid TenantId => id;
    }
}
