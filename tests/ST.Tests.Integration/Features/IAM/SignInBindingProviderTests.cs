using Microsoft.EntityFrameworkCore;
using ST.Domain.Features.IAM.ExternalSignIn.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Features.IAM.ExternalSignIn.Services;
using ST.Persistence.Features.IAM.DataContext;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.Features.IAM;

/// <summary>
/// One active binding per provider and directory across every workspace, enforced by a filtered unique index whose
/// filter is translated per provider. Soft-deleted bindings free the directory again.
/// </summary>
public abstract class SignInBindingProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture> where TFixture : DbFixture
{
    [Fact]
    public async Task ADirectoryCanBeActiveInOnlyOneWorkspace()
    {
        var connection = TestDatabaseProvider.WithDatabase(fixture, $"SignInBindings_{Guid.CreateVersion7():N}");
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        var now = TimeProvider.System.GetUtcNow();

        IamDBContext Context(Guid tenant)
        {
            // <db:PostgreSql>
            if (fixture is PostgreSqlDbFixture)
            {
                return new IamPostgreSqlDBContext(new DbContextOptionsBuilder<IamPostgreSqlDBContext>().UseNpgsql(connection).Options,
                    TimeProvider.System, new TenantScope(tenant));
            }
            // </db:PostgreSql>
            // <db:SqlServer>
            if (fixture is MsSqlDbFixture)
            {
                return new IamSqlServerDBContext(new DbContextOptionsBuilder<IamSqlServerDBContext>().UseSqlServer(connection).Options,
                    TimeProvider.System, new TenantScope(tenant));
            }
            // </db:SqlServer>
            throw TestDatabaseProvider.Unsupported(fixture);
        }

        await using (var db = Context(first))
        {
            await db.Database.MigrateAsync();
            db.WorkspaceSignInBindings.Add(new WorkspaceSignInBinding(first, "Google", "example.org", "example.org", "admin", now));
            db.WorkspaceSignInBindings.Add(new WorkspaceSignInBinding(first, "EntraId", "example.org", "example.org", "admin", now));
            await db.SaveChangesAsync();
        }

        await using (var db = Context(second))
        {
            db.WorkspaceSignInBindings.Add(new WorkspaceSignInBinding(second, "Google", "example.org", "example.org", "admin", now));
            var duplicate = await Assert.ThrowsAnyAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.True(SignInBindingPersistence.IsUniqueViolation(duplicate));
        }

        await using (var db = Context(first))
        {
            var google = await db.WorkspaceSignInBindings.SingleAsync(binding => binding.Provider == "Google");
            google.MarkAsDeleted("admin", now);
            await db.SaveChangesAsync();
        }

        await using (var db = Context(second))
        {
            db.WorkspaceSignInBindings.Add(new WorkspaceSignInBinding(second, "Google", "example.org", "example.org", "admin", now));
            await db.SaveChangesAsync();
            Assert.Single(await db.WorkspaceSignInBindings.ToListAsync());
        }

        await using (var db = Context(first))
        {
            // Tenant isolation: the first workspace sees only its own active Microsoft binding.
            Assert.Equal("EntraId", (await db.WorkspaceSignInBindings.SingleAsync()).Provider);
        }
    }

    private sealed class TenantScope(Guid id) : ICurrentTenantProvider
    {
        public Guid TenantId => id;
    }
}
