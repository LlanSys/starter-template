using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ST.Domain.Features.ControlPlane.Tenants;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Persistence.Features.ControlPlane.DataContext;
using ST.Persistence.Features.ControlPlane.Tenants.Repositories;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.ControlPlane;

public abstract class CustomerNumberTests<TFixture>(TFixture fixture) : IClassFixture<TFixture> where TFixture : DbFixture
{
    [Fact]
    public async Task ExistingCustomersAreNumberedAndLaterNumbersNeverRepeat()
    {
        var connection = TestDatabaseProvider.WithDatabase(fixture, $"CustomerNumbers_{Guid.CreateVersion7():N}");
        var first = NewTenant("first");
        var second = NewTenant("second");
        var demo = NewTenant("demo");
        demo.IsDemo = true;
        var entered = NewTenant("entered");
        var enteredReference = CustomerReferenceFormat.Create("ZZ99", DateTimeOffset.UnixEpoch, 7);
        entered.SetCustomerReference(enteredReference);

        await using (var db = CreateContext(connection))
        {
            var previous = db.Database.GetMigrations().Single(m => m.EndsWith("_AddTenantCustomerReference", StringComparison.Ordinal));
            await db.GetService<IMigrator>().MigrateAsync(previous);

            foreach (var tenant in new[] { first, second, demo, entered })
            {
                db.Tenants.Add(tenant);
                await db.SaveChangesAsync();
            }

            await db.Database.MigrateAsync();
        }

        await using (var db = CreateContext(connection))
        {
            var references = await db.Tenants.ToDictionaryAsync(tenant => tenant.Id, tenant => tenant);
            Assert.Equal(CustomerReferenceFormat.Create(references[first.Id].CreatedAt, 1), references[first.Id].CustomerReference);
            Assert.Equal(CustomerReferenceFormat.Create(references[second.Id].CreatedAt, 2), references[second.Id].CustomerReference);
            Assert.Null(references[demo.Id].CustomerReference);
            Assert.Null(references[Tenant.PlatformTenantId].CustomerReference);
            Assert.Equal(enteredReference, references[entered.Id].CustomerReference);
        }

        var numbers = await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            await using var db = CreateContext(connection);
            return await new TenantRepository(db).NextCustomerNumberAsync(CancellationToken.None);
        }));

        Assert.Equal(Enumerable.Range(3, 20).Select(number => (long)number), numbers.Order());
    }

    private ControlPlaneDBContext CreateContext(string connection)
    {
        // <db:PostgreSql>
        if (fixture is PostgreSqlDbFixture)
        {
            return new ControlPlanePostgreSqlDBContext(
                new DbContextOptionsBuilder<ControlPlanePostgreSqlDBContext>().UseNpgsql(connection).Options, TimeProvider.System);
        }
        // </db:PostgreSql>
        // <db:SqlServer>
        if (fixture is MsSqlDbFixture)
        {
            return new ControlPlaneSqlServerDBContext(
                new DbContextOptionsBuilder<ControlPlaneSqlServerDBContext>().UseSqlServer(connection).Options, TimeProvider.System);
        }
        // </db:SqlServer>
        throw TestDatabaseProvider.Unsupported(fixture);
    }

    private static Tenant NewTenant(string name)
    {
        return new Tenant
        {
            Identifier = name,
            DisplayName = name,
            HostName = name + ".invalid",
            DeploymentStampId = Tenant.PlatformTenantId,
            CreatedAt = TimeProvider.System.GetUtcNow(),
            CreatedBy = "fixture"
        };
    }
}
