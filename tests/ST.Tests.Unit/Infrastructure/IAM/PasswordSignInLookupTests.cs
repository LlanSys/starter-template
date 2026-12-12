using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Features.IAM.Users.Commands;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;
using ST.Persistence.Features.IAM.DataContext;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using IdentitySignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace ST.Tests.Unit.Infrastructure.IAM;

/// <summary>
/// The sign-in form asks for "Username or email". The password check, lockout and failed-attempt count run through
/// ASP.NET Core Identity for the account that was found, whichever of the two was typed.
/// </summary>
public sealed class PasswordSignInLookupTests
{
    private const string Password = "SignInTest!234";

    [Theory]
    [InlineData("amani.wanjiru")]
    [InlineData("AMANI.Wanjiru")]
    [InlineData("amani@jamii.example")]
    [InlineData("Amani@JAMII.Example")]
    [InlineData("  amani@jamii.example ")]
    public async Task User_name_or_email_in_any_case_signs_in_the_account(string typed)
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUserAsync("amani.wanjiru", "amani@jamii.example");

        await fixture.SignInAsync(typed, Password);

        Assert.Equal(user.Id, fixture.SignIn.PasswordAcceptedFor?.Id);
    }

    [Fact]
    public async Task Unknown_account_and_wrong_password_get_the_same_answer()
    {
        using var fixture = new Fixture();
        await fixture.AddUserAsync("amani.wanjiru", "amani@jamii.example");

        var unknown = await fixture.SignInAsync("nobody@jamii.example", Password);
        var wrongPassword = await fixture.SignInAsync("amani@jamii.example", "not-the-password");

        Assert.False(unknown.IsSuccess);
        Assert.False(wrongPassword.IsSuccess);
        Assert.Equal(unknown.Message, wrongPassword.Message);
        Assert.Null(fixture.SignIn.PasswordAcceptedFor);
    }

    [Fact]
    public async Task Wrong_password_by_email_counts_a_failed_attempt_on_that_account()
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUserAsync("amani.wanjiru", "amani@jamii.example");

        await fixture.SignInAsync("AMANI@jamii.example", "not-the-password");
        await fixture.SignInAsync("amani@jamii.example", "still-not-the-password");

        Assert.Equal(2, await fixture.FailedCountAsync(user.Id));
    }

    [Fact]
    public async Task A_user_name_match_wins_over_another_accounts_email()
    {
        using var fixture = new Fixture();
        var named = await fixture.AddUserAsync("baraka@jamii.example", "first@jamii.example");
        await fixture.AddUserAsync("baraka.otieno", "baraka@jamii.example");

        await fixture.SignInAsync("baraka@jamii.example", Password);

        Assert.Equal(named.Id, fixture.SignIn.PasswordAcceptedFor?.Id);
    }

    [Fact]
    public async Task An_email_shared_by_two_accounts_signs_in_neither()
    {
        // The database keeps emails unique within a workspace; this store drops that index to prove the handler
        // refuses rather than picks one if two visible accounts ever share an email.
        using var fixture = new Fixture(allowDuplicateEmails: true);
        var first = await fixture.AddUserAsync("first.user", "shared@jamii.example");
        var second = await fixture.AddUserAsync("second.user", "shared@jamii.example");

        var response = await fixture.SignInAsync("shared@jamii.example", Password);

        Assert.False(response.IsSuccess);
        Assert.Null(fixture.SignIn.PasswordAcceptedFor);
        Assert.Equal(0, await fixture.FailedCountAsync(first.Id));
        Assert.Equal(0, await fixture.FailedCountAsync(second.Id));
    }

    private sealed record TestLoginRequest(string UserName, string Password)
        : LoginRequest(UserName, Password, false, null, "test-device");

    private sealed class Fixture : IDisposable
    {
        private static readonly Guid TenantId = Guid.CreateVersion7();
        private readonly SqliteConnection _connection;
        private readonly TestIamDBContext _context;
        private readonly UserManager<AppUser> _users;
        private readonly Login _login;

        [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
            Justification = "UserManager owns its store and Fixture.Dispose disposes it.")]
        public Fixture(bool allowDuplicateEmails = false)
        {
            var tenant = Substitute.For<ICurrentTenantProvider>();
            tenant.TenantId.Returns(TenantId);
            var actor = Substitute.For<ICurrentActorProvider>();
            actor.ActorId.Returns("test-actor");
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
            _context = new TestIamDBContext(new DbContextOptionsBuilder<TestIamDBContext>().UseSqlite(_connection)
                .ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, DuplicateEmailModelCacheKey>()
                .Options, tenant, actor, allowDuplicateEmails);
            _context.Database.EnsureCreated();
            _users = new UserManager<AppUser>(new UserStore<AppUser, AppRole, TestIamDBContext>(_context),
                Options.Create(new IdentityOptions()), new PasswordHasher<AppUser>(), [new UserValidator<AppUser>()],
                [new PasswordValidator<AppUser>()], new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(),
                null!, NullLogger<UserManager<AppUser>>.Instance);

            var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
            SignIn = new PasswordCheckOnlySignInManager(_users, http);
            var jwt = Substitute.For<IJwtService>();
            _login = new Login(_users, SignIn, http, jwt, Substitute.For<IClaimsService>(),
                Substitute.For<IServiceManager>(), Substitute.For<IIamUnitOfWork>(),
                Options.Create(new JwtSettings()), Options.Create(new MfaSettings()), NullLogger<Login>.Instance,
                new SignInChallengeFactory(jwt, TimeProvider.System), TimeProvider.System);
        }

        public PasswordCheckOnlySignInManager SignIn
        {
            get;
        }

        public async Task<AppUser> AddUserAsync(string userName, string email)
        {
            var user = AppUser.CreateAccount(DateTimeOffset.UnixEpoch, TenantId, userName, "Amani", "Wanjiru",
                email, null, "test-actor");

            user.EmailConfirmed = true;
            user.GrantAccess(DateTimeOffset.UnixEpoch, "test-actor");
            var created = await _users.CreateAsync(user, Password);
            Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Code)));
            return user;
        }

        public Task<AppResponse<LoginResponse>> SignInAsync(string typed, string password)
        {
            return _login.Handle(new LoginCommand(new TestLoginRequest(typed, password)), CancellationToken.None);
        }

        public Task<int> FailedCountAsync(string userId)
        {
            return _context.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.AccessFailedCount).SingleAsync();
        }

        public void Dispose()
        {
            _users.Dispose();
            _context.Dispose();
            _connection.Dispose();
        }
    }

    /// <summary>
    /// Runs Identity's real password check, lockout and failed-attempt count, then records the account whose
    /// password was accepted and stops before issuing a cookie (which needs a full authentication host).
    /// </summary>
    private sealed class PasswordCheckOnlySignInManager(UserManager<AppUser> users, IHttpContextAccessor http)
        : SignInManager<AppUser>(users, http, Substitute.For<IUserClaimsPrincipalFactory<AppUser>>(),
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()), NullLogger<SignInManager<AppUser>>.Instance,
            Substitute.For<IAuthenticationSchemeProvider>(), Substitute.For<IUserConfirmation<AppUser>>())
    {
        public AppUser? PasswordAcceptedFor
        {
            get; private set;
        }

        protected override Task<IdentitySignInResult> SignInOrTwoFactorAsync(AppUser user, bool isPersistent,
            string? loginProvider = null, bool bypassTwoFactor = false)
        {
            PasswordAcceptedFor = user;
            return Task.FromResult(IdentitySignInResult.NotAllowed);
        }
    }

    private sealed class DuplicateEmailModelCacheKey : Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime)
        {
            return (context.GetType(), ((TestIamDBContext)context).AllowDuplicateEmails, designTime);
        }
    }

    private sealed class TestIamDBContext(DbContextOptions<TestIamDBContext> options,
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
