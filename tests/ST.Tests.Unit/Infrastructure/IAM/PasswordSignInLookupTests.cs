using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Features.IAM.Users.Commands;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;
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

    [Theory]
    [InlineData("unknown", "not-the-password")]
    [InlineData("unknown", Password)]
    [InlineData("active", "not-the-password")]
    [InlineData("inactive", "not-the-password")]
    [InlineData("unconfirmed", "not-the-password")]
    [InlineData("locked", "not-the-password")]
    [InlineData("locked", Password)]
    [InlineData("locked and inactive", Password)]
    [InlineData("without a password", "not-the-password")]
    [InlineData("without a password and locked", "not-the-password")]
    public async Task Every_refusal_gives_one_answer_after_one_password_hash(string state, string password)
    {
        using var fixture = new Fixture();

        if (state != "unknown")
        {
            await fixture.AddUserAsync("amani.wanjiru", "amani@jamii.example", user =>
            {
                user.IsActive = !state.Contains("inactive", StringComparison.Ordinal);
                user.EmailConfirmed = state != "unconfirmed";
                user.LockoutEnd = state.Contains("locked", StringComparison.Ordinal) ? DateTimeOffset.UtcNow.AddMinutes(5) : null;
                user.PasswordHash = state.StartsWith("without", StringComparison.Ordinal) ? null : user.PasswordHash;
            });
        }

        var hasher = fixture.CountPasswordHashes();

        var response = await fixture.SignInAsync("amani@jamii.example", password);

        Assert.False(response.IsSuccess);
        Assert.Equal("Invalid user name, email or password. Repeated failed attempts can lock an account. "
            + "If you cannot sign in, reset your password or contact support.", response.Message);

        Assert.Equal(1, hasher.Count);
        Assert.Null(fixture.SignIn.PasswordAcceptedFor);
    }

    [Theory]
    [InlineData("inactive", "This account is inactive. Please contact support.")]
    [InlineData("unconfirmed", "Please confirm your email before logging in.")]
    public async Task Only_the_right_password_learns_why_an_account_cannot_sign_in(string state, string expected)
    {
        using var fixture = new Fixture();
        await fixture.AddUserAsync("amani.wanjiru", "amani@jamii.example", user =>
        {
            user.IsActive = state != "inactive";
            user.EmailConfirmed = state != "unconfirmed";
        });

        var response = await fixture.SignInAsync("amani@jamii.example", Password);

        Assert.False(response.IsSuccess);
        Assert.Equal(expected, response.Message);
        Assert.Null(fixture.SignIn.PasswordAcceptedFor);
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("unconfirmed")]
    public async Task Wrong_passwords_lock_an_account_that_may_not_sign_in(string state)
    {
        using var fixture = new Fixture();
        var user = await fixture.AddUserAsync("amani.wanjiru", "amani@jamii.example", user =>
        {
            user.IsActive = state != "inactive";
            user.EmailConfirmed = state != "unconfirmed";
        });

        var wrong = await fixture.SignInAsync("amani@jamii.example", "not-the-password");
        Assert.Equal(1, await fixture.FailedCountAsync(user.Id));

        for (var attempt = 2; attempt <= 5; attempt++)
        {
            await fixture.SignInAsync("amani@jamii.example", "not-the-password");
        }

        // Locked now, so even the right password gets the answer a wrong one gets.
        var right = await fixture.SignInAsync("amani@jamii.example", Password);
        Assert.Equal(wrong.Message, right.Message);
    }

    private sealed record TestLoginRequest(string UserName, string Password)
        : LoginRequest(UserName, Password, false, null, "test-device");

    private sealed class Fixture : IDisposable
    {
        private readonly SignInLookupStore _store;
        private readonly Login _login;

        public Fixture(bool allowDuplicateEmails = false)
        {
            _store = new SignInLookupStore(allowDuplicateEmails);
            var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
            SignIn = new PasswordCheckOnlySignInManager(_store.Users, http);
            var jwt = Substitute.For<IJwtService>();
            _login = new Login(_store.Users, SignIn, http, jwt, Substitute.For<IClaimsService>(),
                Substitute.For<IServiceManager>(), Substitute.For<IIamUnitOfWork>(),
                Options.Create(new JwtSettings()), Options.Create(new MfaSettings()), NullLogger<Login>.Instance,
                new SignInChallengeFactory(jwt, TimeProvider.System), TimeProvider.System);
        }

        public PasswordCheckOnlySignInManager SignIn
        {
            get;
        }

        public async Task<AppUser> AddUserAsync(string userName, string email, Action<AppUser>? change = null)
        {
            var user = await _store.AddUserAsync(userName, email, Password);

            if (change is not null)
            {
                change(user);
                Assert.True((await _store.Users.UpdateAsync(user)).Succeeded);
            }

            return user;
        }

        public CountingPasswordHasher CountPasswordHashes()
        {
            var hasher = new CountingPasswordHasher();
            _store.Users.PasswordHasher = hasher;
            return hasher;
        }

        public Task<AppResponse<LoginResponse>> SignInAsync(string typed, string password)
        {
            return _login.Handle(new LoginCommand(new TestLoginRequest(typed, password)), CancellationToken.None);
        }

        public Task<int> FailedCountAsync(string userId)
        {
            return _store.Context.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.AccessFailedCount).SingleAsync();
        }

        public void Dispose()
        {
            _store.Dispose();
        }
    }

    /// <summary>Counts the slow work: creating a hash and checking one cost the same.</summary>
    private sealed class CountingPasswordHasher : PasswordHasher<AppUser>
    {
        public int Count
        {
            get; private set;
        }

        public override string HashPassword(AppUser user, string password)
        {
            Count++;
            return base.HashPassword(user, password);
        }

        public override PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
        {
            Count++;
            return base.VerifyHashedPassword(user, hashedPassword, providedPassword);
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
}
