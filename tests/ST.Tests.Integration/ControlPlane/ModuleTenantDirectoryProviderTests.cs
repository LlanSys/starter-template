using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NSubstitute;
using ST.Domain.Features.ControlPlane.Auditing.Contracts.Repositories;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Domain.Features.ControlPlane.Tenants.Enums;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Contracts.Implementations.Common;
using ST.Persistence.Features.ControlPlane;
using ST.Persistence.Features.ControlPlane.DataContext;
using ST.Persistence.Features.ControlPlane.Tenants.Repositories;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.ControlPlane;

/// <summary>Which workspaces a per-workspace worker visits, on the real provider.</summary>
public abstract class ModuleTenantDirectoryProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture> where TFixture : DbFixture
{
    [Fact]
    public async Task OnlyActiveWorkspacesOnThisStampWithALiveEntitlementAreListed()
    {
        var stamp = Guid.CreateVersion7();
        var otherStamp = Guid.CreateVersion7();
        var now = TimeProvider.System.GetUtcNow();
        var connection = TestDatabaseProvider.WithDatabase(fixture, $"ModuleDirectory_{Guid.CreateVersion7():N}");
        var entitled = Workspace(stamp, TenantStatus.Active, 1, ("payments", true, null));
        var casedKey = Workspace(stamp, TenantStatus.Active, 1, ("Payments", true, now.AddDays(1)));
        var notEntitled = Workspace(stamp, TenantStatus.Active, 1, ("iam", true, null));
        var inactiveModule = Workspace(stamp, TenantStatus.Active, 1, ("payments", false, null));
        var expired = Workspace(stamp, TenantStatus.Active, 1, ("payments", true, now.AddDays(-1)));
        var suspended = Workspace(stamp, TenantStatus.Suspended, 1, ("payments", true, null));
        var elsewhere = Workspace(otherStamp, TenantStatus.Active, 1, ("payments", true, null));
        var notSetUp = Workspace(stamp, TenantStatus.Active, 0, ("payments", true, null));

        await using (var seed = Plane(connection))
        {
            await seed.Database.MigrateAsync();
            seed.DeploymentStamps.AddRange(Stamp(stamp), Stamp(otherStamp));
            seed.Tenants.AddRange(entitled, casedKey, notEntitled, inactiveModule, expired, suspended, elsewhere, notSetUp);
            await seed.SaveChangesAsync();
        }

        await using var plane = Plane(connection);
        using var unit = new ControlPlaneUnitOfWork(plane, new TenantRepository(plane), new DeploymentStampRepository(plane), Substitute.For<IImpersonationRecordRepository>());
        var directory = new ModuleTenantDirectory(
            unit,
            Options.Create(new OrgSettings { DeploymentStampId = stamp }),
            TimeProvider.System);

        var payments = await directory.GetActiveTenantsAsync("  PAYMENTS ", default);
        var hosted = await directory.GetHostedTenantsAsync(default);

        // Entitlement is what counts for a module worker; a workspace still being set up has nothing to process yet
        // and costs one empty visit, so only the platform-wide sweep (below) waits for setup.
        Assert.Equal(new[] { entitled.Id, casedKey.Id, notSetUp.Id }.Order(), payments.Order());
        Assert.Equal(new[] { entitled.Id, casedKey.Id, notEntitled.Id, inactiveModule.Id, expired.Id }.Order(), hosted.Order());
        Assert.DoesNotContain(elsewhere.Id, hosted);
        Assert.DoesNotContain(suspended.Id, hosted);
        Assert.DoesNotContain(notSetUp.Id, hosted);
    }

    [Fact]
    public async Task AHostWithoutAStampListsEveryStamp()
    {
        var stamp = Guid.CreateVersion7();
        var other = Guid.CreateVersion7();
        var connection = TestDatabaseProvider.WithDatabase(fixture, $"ModuleDirectory_{Guid.CreateVersion7():N}");
        var first = Workspace(stamp, TenantStatus.Active, 1, ("payments", true, null));
        var second = Workspace(other, TenantStatus.Active, 1, ("payments", true, null));
        await using (var seed = Plane(connection))
        {
            await seed.Database.MigrateAsync();
            seed.DeploymentStamps.AddRange(Stamp(stamp), Stamp(other));
            seed.Tenants.AddRange(first, second);
            await seed.SaveChangesAsync();
        }

        await using var plane = Plane(connection);
        using var unit = new ControlPlaneUnitOfWork(plane, new TenantRepository(plane), new DeploymentStampRepository(plane), Substitute.For<IImpersonationRecordRepository>());
        var directory = new ModuleTenantDirectory(
            unit,
            Options.Create(new OrgSettings()),
            TimeProvider.System);

        var listed = await directory.GetActiveTenantsAsync("payments", default);

        Assert.Contains(first.Id, listed);
        Assert.Contains(second.Id, listed);
    }

    private static DeploymentStamp Stamp(Guid id)
    {
        return new DeploymentStamp { Id = id, Name = $"stamp-{id:N}", TargetResourceGroup = "directory-test", CreatedBy = "directory-test" };
    }

    private static Tenant Workspace(Guid stamp, TenantStatus status, int version, params (string Key, bool Active, DateTimeOffset? Expires)[] modules)
    {
        var id = Guid.CreateVersion7();
        var tenant = new Tenant
        {
            Id = id,
            Identifier = $"directory-{id:N}",
            DisplayName = $"Directory {id:N}",
            HostName = $"{id:N}.invalid",
            DeploymentStampId = stamp,
            MaxUsers = 5,
            CreatedBy = "directory-test",
            Status = status,
            WorkspaceVersion = version
        };

        foreach (var (key, active, expires) in modules)
        {
            tenant.Modules.Add(new TenantModule { TenantId = id, ModuleKey = key, IsActive = active, ExpiresAt = expires, CreatedBy = "directory-test" });
        }

        return tenant;
    }

    private ControlPlaneDBContext Plane(string connection)
    {
        var actor = new Actor();
        // <db:PostgreSql>
        if (fixture is PostgreSqlDbFixture)
        {
            return new ControlPlanePostgreSqlDBContext(new DbContextOptionsBuilder<ControlPlanePostgreSqlDBContext>().UseNpgsql(connection, options => options.MigrationsHistoryTable("__EFMigrationsHistory_ControlPlane")).Options, TimeProvider.System, actor);
        }
        // </db:PostgreSql>
        // <db:SqlServer>
        if (fixture is MsSqlDbFixture)
        {
            return new ControlPlaneSqlServerDBContext(new DbContextOptionsBuilder<ControlPlaneSqlServerDBContext>().UseSqlServer(connection, options => options.MigrationsHistoryTable("__EFMigrationsHistory_ControlPlane")).Options, TimeProvider.System, actor);
        }
        // </db:SqlServer>
        throw TestDatabaseProvider.Unsupported(fixture);
    }

    private sealed class Actor : ICurrentActorProvider
    {
        public string ActorId => "directory-test";
    }
}
