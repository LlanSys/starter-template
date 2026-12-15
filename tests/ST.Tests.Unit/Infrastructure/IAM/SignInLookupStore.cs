using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Persistence.Features.IAM.DataContext;

namespace ST.Tests.Unit.Infrastructure.IAM;

/// <summary>
/// One workspace's accounts on SQLite behind a real <see cref="UserManager{TUser}"/>, for the tests that check which
/// account password and passkey sign-in resolve from the typed "Username or email".
/// </summary>
internal sealed class SignInLookupStore : IDisposable
{
    private readonly SqliteConnection _connection;

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "UserManager owns its store and Dispose disposes it.")]
    public SignInLookupStore(bool allowDuplicateEmails = false)
    {
        Tenant = Substitute.For<ICurrentTenantProvider>();
        Tenant.TenantId.Returns(TenantId);
        var actor = Substitute.For<ICurrentActorProvider>();
        actor.ActorId.Returns("test-actor");
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        Context = new TestIamDBContext(new DbContextOptionsBuilder<TestIamDBContext>().UseSqlite(_connection)
            .ReplaceService<IModelCacheKeyFactory, DuplicateEmailModelCacheKey>()
            .LogTo(Queries.Add, [RelationalEventId.CommandExecuted])
            .Options, Tenant, actor, allowDuplicateEmails);

        Context.Database.EnsureCreated();
        Users = new UserManager<AppUser>(new UserStore<AppUser, AppRole, TestIamDBContext>(Context),
            Options.Create(new IdentityOptions()), new PasswordHasher<AppUser>(), [new UserValidator<AppUser>()],
            [new PasswordValidator<AppUser>()], new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(),
            null!, NullLogger<UserManager<AppUser>>.Instance);
    }

    public Guid TenantId { get; } = Guid.CreateVersion7();

    /// <summary>The database commands run so far, without their parameter values.</summary>
    public List<string> Queries { get; } = [];

    public ICurrentTenantProvider Tenant
    {
        get;
    }

    public TestIamDBContext Context
    {
        get;
    }

    public UserManager<AppUser> Users
    {
        get;
    }

    public async Task<AppUser> AddUserAsync(string userName, string email, string password)
    {
        var user = AppUser.CreateAccount(DateTimeOffset.UnixEpoch, TenantId, userName, "Amani", "Wanjiru",
            email, null, "test-actor");

        user.EmailConfirmed = true;
        user.GrantAccess(DateTimeOffset.UnixEpoch, "test-actor");
        var created = await Users.CreateAsync(user, password);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Code)));
        return user;
    }

    public void Dispose()
    {
        Users.Dispose();
        Context.Dispose();
        _connection.Dispose();
    }

    private sealed class DuplicateEmailModelCacheKey : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime)
        {
            return (context.GetType(), ((TestIamDBContext)context).AllowDuplicateEmails, designTime);
        }
    }

    internal sealed class TestIamDBContext(DbContextOptions<TestIamDBContext> options,
        ICurrentTenantProvider tenant, ICurrentActorProvider actor, bool allowDuplicateEmails)
        : IamDBContext(options, TimeProvider.System, tenant, actor)
    {
        public bool AllowDuplicateEmails { get; } = allowDuplicateEmails;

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

            if (AllowDuplicateEmails)
            {
                var users = builder.Model.FindEntityType(typeof(AppUser))!;
                users.RemoveIndex(users.GetIndexes().Single(index => index.GetDatabaseName() == "UX_AppUsers_Tenant_Email"));
            }
        }
    }
}
