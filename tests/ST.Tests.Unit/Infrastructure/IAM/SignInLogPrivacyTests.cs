using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging;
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
using ST.SharedKernel.Features.IAM.Users.Dtos;
using IdentitySignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace ST.Tests.Unit.Infrastructure.IAM;

/// <summary>
/// Failed sign-ins must not write the typed user name or email to the logs. Expected refusals are Warnings that carry
/// the account id when an account was found; faults stay Errors.
/// </summary>
public sealed class SignInLogPrivacyTests
{
    private const string TypedEmail = "amani@jamii.example";
    private const string TypedUserName = "amani.wanjiru";
    private const string Password = "SignInTest!234";

    [Fact]
    public async Task Unknown_user_name_is_not_logged_and_is_a_warning()
    {
        using var fixture = new Fixture();

        var response = await fixture.SignInAsync(TypedEmail);

        Assert.False(response.IsSuccess);
        var entry = Assert.Single(fixture.Logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(3496, entry.EventId);
        AssertNothingIdentifiesThePerson(fixture, TypedEmail);
    }

    [Fact]
    public async Task Wrong_password_logs_the_account_id_only_as_a_warning()
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUserAsync();
        fixture.SignIn.Result = IdentitySignInResult.Failed;

        var response = await fixture.SignInAsync(TypedUserName);

        Assert.False(response.IsSuccess);
        var entry = Assert.Single(fixture.Logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(3497, entry.EventId);
        Assert.Contains(user.Id, entry.Message, StringComparison.Ordinal);
        Assert.Contains("wrong password", entry.Message, StringComparison.Ordinal);
        AssertNothingIdentifiesThePerson(fixture, TypedUserName);
    }

    [Fact]
    public async Task Locked_out_account_logs_the_account_id_only_as_a_warning()
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUserAsync();
        fixture.SignIn.Result = IdentitySignInResult.LockedOut;

        var response = await fixture.SignInAsync(TypedUserName);

        Assert.False(response.IsSuccess);
        var entry = Assert.Single(fixture.Logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains(user.Id, entry.Message, StringComparison.Ordinal);
        Assert.Contains("locked out", entry.Message, StringComparison.Ordinal);
        AssertNothingIdentifiesThePerson(fixture, TypedUserName);
    }

    [Fact]
    public async Task Inactive_account_logs_the_account_id_only_as_a_warning()
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUserAsync(active: false);
        fixture.SignIn.Result = IdentitySignInResult.Success;

        var response = await fixture.SignInAsync(TypedUserName);

        Assert.False(response.IsSuccess);
        var entry = Assert.Single(fixture.Logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains(user.Id, entry.Message, StringComparison.Ordinal);
        Assert.Contains("inactive", entry.Message, StringComparison.Ordinal);
        AssertNothingIdentifiesThePerson(fixture, TypedUserName);
    }

    [Fact]
    public async Task Unconfirmed_email_logs_the_account_id_only_as_a_warning()
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUserAsync(emailConfirmed: false);
        fixture.SignIn.Result = IdentitySignInResult.Success;

        var response = await fixture.SignInAsync(TypedUserName);

        Assert.False(response.IsSuccess);
        var entry = Assert.Single(fixture.Logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains(user.Id, entry.Message, StringComparison.Ordinal);
        Assert.Contains("not confirmed", entry.Message, StringComparison.Ordinal);
        AssertNothingIdentifiesThePerson(fixture, TypedUserName);
    }

    [Fact]
    public async Task A_fault_during_sign_in_is_an_error_that_logs_the_account_id_only()
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUserAsync();
        fixture.SignIn.Failure = new TimeoutException("The identity store did not answer.");

        await Assert.ThrowsAsync<TimeoutException>(() => fixture.SignInAsync(TypedUserName));

        var entry = Assert.Single(fixture.Logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal(3451, entry.EventId);
        Assert.Contains(user.Id, entry.Message, StringComparison.Ordinal);
        AssertNothingIdentifiesThePerson(fixture, TypedUserName);
    }

    private static void AssertNothingIdentifiesThePerson(Fixture fixture, string typed)
    {
        Assert.NotEmpty(fixture.Logger.Entries);

        foreach (var entry in fixture.Logger.Entries)
        {
            foreach (var value in new[] { typed, TypedEmail, TypedUserName })
            {
                Assert.DoesNotContain(value, entry.Message, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(value, entry.Exception?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(entry.Values, field => string.Equals(field, value, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    private sealed record TestLoginRequest(string UserName, string Password)
        : LoginRequest(UserName, Password, false, null, "test-device");

    private sealed record LogEntry(LogLevel Level, int EventId, string Message, Exception? Exception, IReadOnlyList<string?> Values);

    private sealed class CapturingLogger : ILogger<Login>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            // Keep the structured values too: sinks such as Seq store them apart from the rendered message.
            var values = state is IEnumerable<KeyValuePair<string, object?>> fields
                ? fields.Select(field => field.Value?.ToString()).ToList()
                : [];

            Entries.Add(new LogEntry(logLevel, eventId.Id, formatter(state, exception), exception, values));
        }
    }

    private sealed class Fixture : IDisposable
    {
        private static readonly Guid TenantId = Guid.CreateVersion7();
        private readonly SqliteConnection _connection;
        private readonly TestIamDBContext _context;
        private readonly UserManager<AppUser> _users;
        private readonly Login _login;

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
            _context = new TestIamDBContext(new DbContextOptionsBuilder<TestIamDBContext>().UseSqlite(_connection).Options, tenant, actor);
            _context.Database.EnsureCreated();
            _users = new UserManager<AppUser>(new UserStore<AppUser, AppRole, TestIamDBContext>(_context),
                Options.Create(new IdentityOptions()), new PasswordHasher<AppUser>(), [new UserValidator<AppUser>()],
                [new PasswordValidator<AppUser>()], new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(),
                null!, NullLogger<UserManager<AppUser>>.Instance);

            var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
            SignIn = new ScriptedSignInManager(_users, http);
            var jwt = Substitute.For<IJwtService>();
            _login = new Login(_users, SignIn, http, jwt, Substitute.For<IClaimsService>(),
                Substitute.For<IServiceManager>(), Substitute.For<IIamUnitOfWork>(),
                Options.Create(new JwtSettings()), Options.Create(new MfaSettings()), Logger,
                new SignInChallengeFactory(jwt, TimeProvider.System), TimeProvider.System);
        }

        public CapturingLogger Logger { get; } = new();

        public ScriptedSignInManager SignIn
        {
            get;
        }

        public async Task<AppUser> AddUserAsync(bool emailConfirmed = true, bool active = true)
        {
            var user = AppUser.CreateAccount(DateTimeOffset.UnixEpoch, TenantId, TypedUserName, "Amani", "Wanjiru",
                TypedEmail, null, "test-actor");

            user.EmailConfirmed = emailConfirmed;

            if (active)
            {
                user.GrantAccess(DateTimeOffset.UnixEpoch, "test-actor");
            }

            Assert.True((await _users.CreateAsync(user, Password)).Succeeded);
            return user;
        }

        public Task<ST.SharedKernel.Dtos.Common.AppResponse<LoginResponse>> SignInAsync(string typedUserName)
        {
            return _login.Handle(new LoginCommand(new TestLoginRequest(typedUserName, "not-the-password")), CancellationToken.None);
        }

        public void Dispose()
        {
            _users.Dispose();
            _context.Dispose();
            _connection.Dispose();
        }
    }

    /// <summary>Returns a chosen password check result, or throws, without running the real cookie sign-in.</summary>
    private sealed class ScriptedSignInManager(UserManager<AppUser> users, IHttpContextAccessor http)
        : SignInManager<AppUser>(users, http, Substitute.For<IUserClaimsPrincipalFactory<AppUser>>(),
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()), NullLogger<SignInManager<AppUser>>.Instance,
            Substitute.For<IAuthenticationSchemeProvider>(), Substitute.For<IUserConfirmation<AppUser>>())
    {
        public IdentitySignInResult Result { get; set; } = IdentitySignInResult.Failed;

        public Exception? Failure
        {
            get; set;
        }

        public override Task<IdentitySignInResult> CheckPasswordSignInAsync(AppUser user, string password, bool lockoutOnFailure)
        {
            return Failure is null ? Task.FromResult(Result) : Task.FromException<IdentitySignInResult>(Failure);
        }

        public override Task<IdentitySignInResult> PasswordSignInAsync(AppUser user, string password,
            bool isPersistent, bool lockoutOnFailure)
        {
            return Failure is null ? Task.FromResult(Result) : Task.FromException<IdentitySignInResult>(Failure);
        }
    }

    private sealed class TestIamDBContext(DbContextOptions<TestIamDBContext> options,
        ICurrentTenantProvider tenant, ICurrentActorProvider actor) : IamDBContext(options, TimeProvider.System, tenant, actor)
    {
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
