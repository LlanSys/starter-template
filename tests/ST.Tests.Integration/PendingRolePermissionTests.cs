using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared;
using ST.Domain.Shared.Contracts.Common;
using ST.Persistence.Features.IAM.DataContext;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration;

/// <summary>
/// The top-up finds roles waiting for optional permissions with a database query over a list column, which each
/// provider stores differently. Roles that existed before the column wait for nothing.
/// </summary>
public abstract class PendingRolePermissionTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
    where TFixture : DbFixture
{
    [Fact]
    public async Task OnlyRolesWithPendingPermissionsAreFoundAndOlderRolesHaveNone()
    {
        await using var services = Services();
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IamDBContext>();
        var tenant = Tenant.PlatformTenantId;

        try
        {
            await context.GetService<IMigrator>().MigrateAsync("AddSignInDirectoryBindings");
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Roles" ("Id", "Name", "NormalizedName", "TenantId", "TemplateKey", "TemplateVersion", "IsDeleted")
                VALUES ({"older"}, {"Older"}, {"OLDER"}, {tenant}, {"front-desk"}, {1}, {false})
                """);

            await context.Database.MigrateAsync();
            context.Roles.Add(new AppRole
            {
                Id = "waiting",
                Name = "Waiting",
                NormalizedName = "WAITING",
                TenantId = tenant,
                PendingOptionalPermissionKeys = [" Payments.View", "payments.view", "orders.view"]
            });

            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var waiting = await context.Roles.Where(role => role.PendingOptionalPermissionKeys.Length > 0).ToListAsync();

            Assert.Equal(["payments.view", "orders.view"], Assert.Single(waiting).PendingOptionalPermissionKeys);
            Assert.Empty((await context.Roles.SingleAsync(role => role.Id == "older")).PendingOptionalPermissionKeys);
        }
        finally
        {
            await context.Database.EnsureDeletedAsync();
        }
    }

    private ServiceProvider Services()
    {
        var dbProvider = TestDatabaseProvider.ProviderOf(fixture);
        var connection = TestDatabaseProvider.WithDatabase(fixture, $"PendingRoles{Guid.CreateVersion7():N}");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ICurrentTenantProvider>(new FixedTenant());
        services.AddSingleton<ICurrentActorProvider>(new FixedActor());
        // <db:PostgreSql>
        if (DatabaseProviders.Is(dbProvider, DatabaseProviders.PostgreSql))
        {
            services.AddDbContext<IamDBContext, IamPostgreSqlDBContext>(options => options.UseNpgsql(connection));
        }
        // </db:PostgreSql>
        // <db:SqlServer>
        if (DatabaseProviders.Is(dbProvider, DatabaseProviders.SqlServer))
        {
            services.AddDbContext<IamDBContext, IamSqlServerDBContext>(options => options.UseSqlServer(connection));
        }
        // </db:SqlServer>
        return services.BuildServiceProvider();
    }

    private sealed class FixedTenant : ICurrentTenantProvider
    {
        public Guid TenantId => Tenant.PlatformTenantId;
    }

    private sealed class FixedActor : ICurrentActorProvider
    {
        public string ActorId => "PendingRolePermissionTests";
    }
}
