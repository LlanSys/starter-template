using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using ST.Application.Features.Shared.Payments.QueryHandlers;
using ST.Domain.Features.Shared.Contracts;
using ST.Domain.Features.Shared.Payments.Contracts.Repositories;
using ST.Domain.Features.Shared.Payments.Entities;
using ST.Domain.Shared;
using ST.Domain.Shared.Contracts.Common;
using ST.Domain.Shared.ValueObjects;
using ST.Persistence.Common.Repositories;
using ST.Persistence.Features.Shared.DataContext;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration;

/// <summary>
/// The payment history search ignores case and treats typed wildcards literally on every provider. PostgreSQL compares
/// text case-sensitively, so a plain <c>Contains</c> there misses rows that SQL Server finds.
/// </summary>
public abstract class PaymentHistorySearchTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>, IAsyncLifetime
    where TFixture : DbFixture
{
    private static readonly Guid TenantId = Guid.Parse("0194f700-0000-7000-8000-0000000000a1");
    private ServiceProvider _services = null!;

    public async Task InitializeAsync()
    {
        var dbProvider = TestDatabaseProvider.ProviderOf(fixture);
        var connection = TestDatabaseProvider.WithDatabase(fixture, $"PaymentSearch{Guid.CreateVersion7():N}");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ICurrentTenantProvider>(new FixedTenant());
        services.AddSingleton<ICurrentActorProvider>(new FixedActor());
        // <db:PostgreSql>
        if (DatabaseProviders.Is(dbProvider, DatabaseProviders.PostgreSql))
        {
            services.AddDbContext<SharedDBContext, SharedPostgreSqlDBContext>(options => options.UseNpgsql(connection));
        }
        // </db:PostgreSql>
        // <db:SqlServer>
        if (DatabaseProviders.Is(dbProvider, DatabaseProviders.SqlServer))
        {
            services.AddDbContext<SharedDBContext, SharedSqlServerDBContext>(options => options.UseSqlServer(connection));
        }
        // </db:SqlServer>
        _services = services.BuildServiceProvider();

        await using var scope = _services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SharedDBContext>();
        await context.Database.MigrateAsync();
        context.Set<PaymentRecord>().AddRange(
            Payment("INV-Acme-001", "mpesa", "QWE123ABC"),
            Payment("INV-Beta-100%", "mpesa", null),
            Payment("INV-Gamma_7", "stripe", "pi_AbC999"));
        await context.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using (var scope = _services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SharedDBContext>().Database.EnsureDeletedAsync();
        }

        await _services.DisposeAsync();
    }

    [Theory]
    [InlineData("acme", new[] { "INV-Acme-001" })]
    [InlineData("ACME", new[] { "INV-Acme-001" })]
    [InlineData(" qwe123 ", new[] { "INV-Acme-001" })]
    [InlineData("PI_ABC", new[] { "INV-Gamma_7" })]
    [InlineData("PIXABC", new string[0])]
    [InlineData("abc9", new[] { "INV-Gamma_7" })]
    [InlineData("100%", new[] { "INV-Beta-100%" })]
    [InlineData("a%a", new string[0])]
    [InlineData("gamma_7", new[] { "INV-Gamma_7" })]
    [InlineData("gamma-7", new string[0])]
    [InlineData("zeta", new string[0])]
    public async Task History_search_ignores_case_and_matches_wildcards_literally(string search, string[] expected)
    {
        await using var scope = _services.CreateAsyncScope();
        var handler = new GetPaymentHistoryHandler(UnitOfWorkFor(scope));

        var result = await handler.Handle(new GetPaymentHistoryQuery(SearchTerm: search), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(expected, result.Data!.Items.Select(item => item.PaymentReference).Order(StringComparer.Ordinal));
        Assert.Equal(expected.Length, result.Data.TotalRecords);
    }

    [Fact]
    public async Task History_without_a_search_returns_every_payment()
    {
        await using var scope = _services.CreateAsyncScope();
        var handler = new GetPaymentHistoryHandler(UnitOfWorkFor(scope));

        var result = await handler.Handle(new GetPaymentHistoryQuery(), CancellationToken.None);

        Assert.Equal(3, result.Data!.Items.Count);
    }

    [Fact]
    public async Task Repository_search_rejects_missing_columns()
    {
        await using var scope = _services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SharedDBContext>();
        var repository = new PaymentRepository(context);

        Assert.Throws<ArgumentNullException>(() => repository.WhereAnyContains(context.Set<PaymentRecord>(), "x", null!));
        Assert.Throws<ArgumentException>(() => repository.WhereAnyContains(context.Set<PaymentRecord>(), "x"));
    }

    private static ISharedUnitOfWork UnitOfWorkFor(AsyncServiceScope scope)
    {
        var unit = Substitute.For<ISharedUnitOfWork>();
        unit.PaymentRecordRepository.Returns(new PaymentRepository(scope.ServiceProvider.GetRequiredService<SharedDBContext>()));
        return unit;
    }

    private static PaymentRecord Payment(string customerReference, string provider, string? providerReference)
    {
        var record = new PaymentRecord(Guid.CreateVersion7(), new Money(100m, "KES"), "Test payment", customerReference, provider) { CreatedBy = "PaymentHistorySearchTests" };
        record.UpdateStatus(DateTimeOffset.UtcNow, ST.Domain.Features.Shared.Payments.Enums.PaymentStatus.Pending, providerReference);
        return record;
    }

    private sealed class PaymentRepository(SharedDBContext context) : Repository<PaymentRecord>(context), IPaymentRecordRepository;

    private sealed class FixedTenant : ICurrentTenantProvider
    {
        public Guid TenantId => PaymentHistorySearchTests<TFixture>.TenantId;
    }

    private sealed class FixedActor : ICurrentActorProvider
    {
        public string ActorId => "PaymentHistorySearchTests";
    }
}
