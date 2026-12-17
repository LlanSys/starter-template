using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using ST.Application.Features.IAM.Users.Queries;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Features.IAM.AspNetCoreIdentity.QueryHandlers;
using ST.Persistence.Common;
using ST.Persistence.Features.IAM.DataContext;
using ST.SharedKernel.Features.IAM.Users.Dtos;

namespace ST.Tests.Unit.Infrastructure.IAM;

/// <summary>
/// The account search ignores case. SQLite's plain <c>Contains</c> (instr) compares case-sensitively, like some server databases, so
/// these tests run the real query and would miss "amani" in "Amani" without a provider-aware search.
/// </summary>
public sealed class AdminUserSearchTests
{
    [Theory]
    [InlineData("amani")]
    [InlineData("AMANI")]
    [InlineData("wanjiru")]
    [InlineData("Amani.W@Jamii")]
    [InlineData(" AMANI.W ")]
    public async Task Admin_user_search_ignores_case_in_every_searched_field(string search)
    {
        using var fixture = new Fixture();
        await fixture.AddUserAsync("amani.w", "Amani", "Wanjiru", "amani.w@jamii.example");
        await fixture.AddUserAsync("baraka.o", "Baraka", "Otieno", "baraka.o@jamii.example");

        var found = await fixture.SearchAsync(search);

        Assert.Equal(["amani.w"], found);
    }

    [Theory]
    [InlineData("%")]
    [InlineData("_")]
    [InlineData("[a]mani")]
    public async Task Admin_user_search_matches_typed_wildcards_literally(string search)
    {
        using var fixture = new Fixture();
        await fixture.AddUserAsync("amani.w", "Amani", "Wanjiru", "amani.w@jamii.example");

        Assert.Empty(await fixture.SearchAsync(search));
    }

    [Fact]
    public async Task Search_helper_skips_null_columns_and_keeps_other_matches()
    {
        using var fixture = new Fixture();
        await fixture.AddUserAsync("amani.w", "Amani", "Wanjiru", "amani.w@jamii.example");

        var found = await fixture.Context.Users.AsNoTracking()
            .WhereAnyContains(fixture.Context, "WANJIRU", user => user.PhoneNumber, user => user.LastName)
            .Select(user => user.UserName).ToListAsync();

        Assert.Equal(["amani.w"], found);
    }

    [Theory]
    [InlineData("acme", "%acme%")]
    [InlineData("  100% ", @"%100\%%")]
    [InlineData(@"a_b[c]\d", @"%a\_b\[c]\\d%")]
    public void Contains_pattern_escapes_wildcards(string text, string pattern)
    {
        Assert.Equal(pattern, TextSearch.ContainsPattern(text));
    }

    private sealed class Fixture : IDisposable
    {
        private static readonly Guid TenantId = Guid.CreateVersion7();
        private readonly SqliteConnection _connection;
        private readonly UserManager<AppUser> _users;

        [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
            Justification = "UserManager owns its store and Fixture.Dispose disposes it.")]
        public Fixture()
        {
            var tenant = Substitute.For<ICurrentTenantProvider>();
            tenant.TenantId.Returns(TenantId);
            var actor = Substitute.For<ICurrentActorProvider>();
            actor.ActorId.Returns("test-actor");
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
            Context = new TestIamDBContext(new DbContextOptionsBuilder<TestIamDBContext>().UseSqlite(_connection).Options, tenant, actor);
            Context.Database.EnsureCreated();
            _users = new UserManager<AppUser>(new UserStore<AppUser, AppRole, TestIamDBContext>(Context),
                Options.Create(new IdentityOptions()), new PasswordHasher<AppUser>(), [new UserValidator<AppUser>()],
                [new PasswordValidator<AppUser>()], new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(),
                null!, NullLogger<UserManager<AppUser>>.Instance);
        }

        public TestIamDBContext Context
        {
            get;
        }

        public async Task AddUserAsync(string userName, string firstName, string lastName, string email)
        {
            var user = AppUser.CreateAccount(DateTimeOffset.UnixEpoch, TenantId, userName, firstName, lastName, email, null, "test-actor");
            var created = await _users.CreateAsync(user);
            Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Code)));
        }

        public async Task<string[]> SearchAsync(string search)
        {
            var response = await new GetAdminUsers(_users, Context)
                .Handle(new GetAdminUsersQuery(new AdminUserSearchRequest(GlobalSearch: search)), CancellationToken.None);

            Assert.True(response.IsSuccess, response.Message);
            return response.Data!.Items.Select(item => item.UserName).Order(StringComparer.Ordinal).ToArray();
        }

        public void Dispose()
        {
            _users.Dispose();
            Context.Dispose();
            _connection.Dispose();
        }
    }

    internal sealed class TestIamDBContext(DbContextOptions<TestIamDBContext> options,
        ICurrentTenantProvider tenant, ICurrentActorProvider actor)
        : IamDBContext(options, TimeProvider.System, tenant, actor)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            base.ConfigureConventions(configurationBuilder);
            // SQLite cannot compare DateTimeOffset text; the server providers can. Store the instant as a number in tests.
            configurationBuilder.Properties<DateTimeOffset>().HaveConversion<Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter>();
            configurationBuilder.Properties<DateTimeOffset?>().HaveConversion<Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter>();
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            // SQLite has no generated rowversion; keep the concurrency token with supplied test values.
            foreach (var entity in builder.Model.GetEntityTypes())
            {
                var rowVersion = entity.FindProperty("RowVersion");

                if (rowVersion is not null)
                {
                    rowVersion.ValueGenerated = ValueGenerated.Never;
                }
            }
        }
    }
}
