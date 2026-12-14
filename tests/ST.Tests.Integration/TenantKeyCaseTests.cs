using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Domain.Shared;
using ST.Domain.Shared.Contracts.Common;
using ST.Persistence.Common;
using ST.Persistence.Features.ControlPlane.DataContext;
using ST.Persistence.Features.ControlPlane.Tenants.Repositories;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration;

/// <summary>
/// Tenant keys are stored in one form, so queries compare them with plain equality, and the workspace display-name search
/// ignores case. Both must hold on every provider, including the ones that compare text case-sensitively.
/// </summary>
public abstract class TenantKeyCaseTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>, IAsyncLifetime
    where TFixture : DbFixture
{
    private static readonly Guid DefaultStampId = Guid.Parse("0194f700-0000-7000-8000-000000000001");
    private ServiceProvider _services = null!;

    public async Task InitializeAsync()
    {
        var dbProvider = TestDatabaseProvider.ProviderOf(fixture);
        var connection = TestDatabaseProvider.WithDatabase(fixture, $"TenantKeyCase{Guid.CreateVersion7():N}");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ICurrentTenantProvider>(new FixedTenant());
        services.AddSingleton<ICurrentActorProvider>(new FixedActor());
        // <db:PostgreSql>
        if (DatabaseProviders.Is(dbProvider, DatabaseProviders.PostgreSql))
        {
            services.AddDbContext<ControlPlaneDBContext, ControlPlanePostgreSqlDBContext>(options => options.UseNpgsql(connection));
        }
        // </db:PostgreSql>
        // <db:SqlServer>
        if (DatabaseProviders.Is(dbProvider, DatabaseProviders.SqlServer))
        {
            services.AddDbContext<ControlPlaneDBContext, ControlPlaneSqlServerDBContext>(options => options.UseSqlServer(connection));
        }
        // </db:SqlServer>
        _services = services.BuildServiceProvider();

        await using var scope = _services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ControlPlaneDBContext>();
        await context.Database.MigrateAsync();
        context.Tenants.AddRange(
            NewTenant("acme-holdings", "Acme Holdings", "Shop.Example.COM."),
            NewTenant("acme-east", "ACME East", "east.example.com"),
            NewTenant("beta", "Beta 100% Ltd", "beta.example.com"),
            NewTenant("gamma", "Gamma_Co", "gamma.example.com", "Billing@Gamma.example"));
        await context.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using (var scope = _services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ControlPlaneDBContext>().Database.EnsureDeletedAsync();
        }

        await _services.DisposeAsync();
    }

    [Fact]
    public async Task Host_name_is_stored_normalized_and_found_by_equality()
    {
        await using var scope = _services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ControlPlaneDBContext>();
        var host = TenantKeys.NormalizeHostName("SHOP.example.com");

        var stored = await context.Tenants.AsNoTracking().Where(tenant => tenant.HostName == host).Select(tenant => tenant.Identifier).ToListAsync();

        Assert.Equal(["acme-holdings"], stored);
    }

    [Theory]
    [InlineData("acme", new[] { "ACME East", "Acme Holdings" })]
    [InlineData("ACME", new[] { "ACME East", "Acme Holdings" })]
    [InlineData(" holdings ", new[] { "Acme Holdings" })]
    [InlineData("100%", new[] { "Beta 100% Ltd" })]
    [InlineData("a_c", new[] { "Gamma_Co" })]
    [InlineData("mma%", new string[0])]
    [InlineData("a%e", new string[0])]
    [InlineData("[a]cme", new string[0])]
    [InlineData("zeta", new string[0])]
    public async Task Display_name_search_ignores_case_and_matches_wildcards_literally(string search, string[] expected)
    {
        await using var scope = _services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ControlPlaneDBContext>();
        var repository = new TenantRepository(context);

        var found = await repository.WhereDisplayNameContains(context.Tenants.AsNoTracking(), search)
            .Select(tenant => tenant.DisplayName).ToListAsync();

        Assert.Equal(expected, found.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("BILLING@gamma", new[] { "gamma" })]
    [InlineData("east", new[] { "acme-east" })]
    [InlineData("example", new[] { "gamma" })]
    public async Task Search_over_several_columns_matches_any_column_and_skips_nulls(string search, string[] expected)
    {
        await using var scope = _services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ControlPlaneDBContext>();

        var found = await context.Tenants.AsNoTracking()
            .WhereAnyContains(context, search, tenant => tenant.ContactEmail, tenant => tenant.DisplayName)
            .Select(tenant => tenant.Identifier).ToListAsync();

        Assert.Equal(expected, found.Order(StringComparer.Ordinal));
    }

    private static Tenant NewTenant(string identifier, string displayName, string hostName, string? contactEmail = null) => new()
    {
        ContactEmail = contactEmail,
        Identifier = identifier,
        DisplayName = displayName,
        HostName = hostName,
        DeploymentStampId = DefaultStampId,
        CreatedBy = "TenantKeyCaseTests",
        MaxUsers = 5
    };

    private sealed class FixedTenant : ICurrentTenantProvider
    {
        public Guid TenantId => Tenant.PlatformTenantId;
    }

    private sealed class FixedActor : ICurrentActorProvider
    {
        public string ActorId => "TenantKeyCaseTests";
    }
}
