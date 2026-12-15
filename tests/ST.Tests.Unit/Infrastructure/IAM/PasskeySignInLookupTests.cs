using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using ST.Application.Contracts.Interfaces.Common;
using ST.Application.Features.IAM.Users.Commands;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;

namespace ST.Tests.Unit.Infrastructure.IAM;

/// <summary>
/// Passkey sign-in resolves the typed "Username or email" to the same account as password sign-in, both when it asks
/// for options and when it checks the passkey.
/// </summary>
public sealed class PasskeySignInLookupTests
{
    private const string Refused = "Invalid login attempt.";

    // The account and its passkey were found, so the handler got as far as checking the signature, which fails here.
    private const string ReachedSignatureCheck = "Passkey assertion failed.";

    [Theory]
    [InlineData("amani.wanjiru")]
    [InlineData("AMANI.Wanjiru")]
    [InlineData("amani@jamii.example")]
    [InlineData("Amani@JAMII.Example")]
    [InlineData("  amani@jamii.example ")]
    public async Task User_name_or_email_in_any_case_finds_the_account(string typed)
    {
        using var fixture = new Fixture();
        var (user, passkey) = await fixture.AddUserWithPasskeyAsync("amani.wanjiru", "amani@jamii.example");

        var options = await fixture.RequestOptionsAsync(typed);
        var signIn = await fixture.SignInAsync(typed, passkey);

        Assert.True(options.IsSuccess, options.Message);
        Assert.Equal(user.Id, fixture.OptionsIssuedFor);
        Assert.Equal(ReachedSignatureCheck, signIn.Message);
        Assert.Equal(user.Id, fixture.SignatureCheckedFor);
    }

    [Fact]
    public async Task An_unknown_account_gets_the_generic_refusal()
    {
        using var fixture = new Fixture();
        var (_, passkey) = await fixture.AddUserWithPasskeyAsync("amani.wanjiru", "amani@jamii.example");

        var options = await fixture.RequestOptionsAsync("nobody@jamii.example");
        var signIn = await fixture.SignInAsync("nobody@jamii.example", passkey);

        fixture.AssertRefused(options, signIn);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_user_name_match_wins_over_another_accounts_email(bool namedAccountFirst)
    {
        // Both orders, because an either-or query returns whichever row the database reaches first.
        using var fixture = new Fixture();
        var firstAdded = await (namedAccountFirst ? AddNamedAsync() : AddEmailedAsync());
        var secondAdded = await (namedAccountFirst ? AddEmailedAsync() : AddNamedAsync());
        var (named, emailed) = namedAccountFirst ? (firstAdded, secondAdded) : (secondAdded, firstAdded);

        var options = await fixture.RequestOptionsAsync("baraka@jamii.example");
        var otherPasskey = await fixture.SignInAsync("baraka@jamii.example", emailed.Passkey);

        Assert.True(options.IsSuccess, options.Message);
        Assert.Equal(named.User.Id, fixture.OptionsIssuedFor);
        Assert.Equal(Refused, otherPasskey.Message);
        Assert.Null(fixture.SignatureCheckedFor);

        var ownPasskey = await fixture.SignInAsync("baraka@jamii.example", named.Passkey);

        Assert.Equal(ReachedSignatureCheck, ownPasskey.Message);
        Assert.Equal(named.User.Id, fixture.SignatureCheckedFor);

        Task<(AppUser User, byte[] Passkey)> AddNamedAsync()
        {
            return fixture.AddUserWithPasskeyAsync("baraka@jamii.example", "first@jamii.example");
        }

        Task<(AppUser User, byte[] Passkey)> AddEmailedAsync()
        {
            return fixture.AddUserWithPasskeyAsync("baraka.otieno", "baraka@jamii.example");
        }
    }

    [Fact]
    public async Task An_email_shared_by_two_accounts_matches_neither()
    {
        // The database keeps emails unique within a workspace; this store drops that index to prove the handlers
        // refuse rather than pick one if two visible accounts ever share an email.
        using var fixture = new Fixture(allowDuplicateEmails: true);
        var first = await fixture.AddUserWithPasskeyAsync("first.user", "shared@jamii.example");
        var second = await fixture.AddUserWithPasskeyAsync("second.user", "shared@jamii.example");

        var options = await fixture.RequestOptionsAsync("shared@jamii.example");

        fixture.AssertRefused(options, await fixture.SignInAsync("shared@jamii.example", first.Passkey));
        fixture.AssertRefused(options, await fixture.SignInAsync("shared@jamii.example", second.Passkey));
    }

    [Fact]
    public async Task An_account_that_is_not_a_persons_matches_neither_handler()
    {
        using var fixture = new Fixture();
        var (user, passkey) = await fixture.AddUserWithPasskeyAsync("support.proxy", "support@jamii.example");
        user.MarkAsSupportProxy();
        await fixture.SaveAsync();

        var options = await fixture.RequestOptionsAsync("support.proxy");
        var signIn = await fixture.SignInAsync("support.proxy", passkey);

        fixture.AssertRefused(options, signIn);
    }

    [Fact]
    public async Task A_failed_passkey_check_logs_the_account_id_and_not_the_typed_text()
    {
        using var fixture = new Fixture();
        var (user, passkey) = await fixture.AddUserWithPasskeyAsync("amani.wanjiru", "amani@jamii.example");
        fixture.FailSignatureCheckWith(new InvalidOperationException("The signature is not valid."));

        await fixture.SignInAsync("Amani@jamii.example", passkey);

        var entry = Assert.Single(fixture.LogEntries);
        Assert.Contains(user.Id, entry, StringComparison.Ordinal);
        Assert.DoesNotContain("amani@jamii.example", entry, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("amani.wanjiru", entry, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly SignInLookupStore _store;
        private readonly IPasskeyService _passkeys = Substitute.For<IPasskeyService>();
        private readonly CapturingLogger _logger = new();
        private readonly RequestPasskeyLoginOptions _requestOptions;
        private readonly LoginWithPasskey _login;

        public Fixture(bool allowDuplicateEmails = false)
        {
            _store = new SignInLookupStore(allowDuplicateEmails);
            var unitOfWork = Substitute.For<IIamUnitOfWork>();
            unitOfWork.PasskeyChallengeRepository
                .ConsumeAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
                .Returns("{}");

            unitOfWork.PasskeyChallengeRepository
                .ReplaceAsync(Arg.Do<PasskeyChallenge>(challenge => OptionsIssuedFor = challenge.CreatedBy), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);

            _passkeys.RequestAssertionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(JsonSerializer.SerializeToElement(Array.Empty<string>()));

            _passkeys.MakeAssertionAsync(Arg.Do<AppUser>(user => SignatureCheckedFor = user.Id), Arg.Any<JsonElement>(),
                    Arg.Any<JsonElement>(), Arg.Any<byte[]>(), Arg.Any<uint>(), Arg.Any<CancellationToken>())
                .Returns((uint?)null);

            _requestOptions = new RequestPasskeyLoginOptions(_passkeys, _store.Users, unitOfWork, _store.Tenant,
                TimeProvider.System);

            _login = new LoginWithPasskey(_store.Users, new HttpContextAccessor(), Substitute.For<IJwtService>(),
                Substitute.For<IClaimsService>(), Substitute.For<IServiceManager>(), unitOfWork, _passkeys,
                TimeProvider.System, Options.Create(new JwtSettings()), _logger);
        }

        public string? OptionsIssuedFor
        {
            get; private set;
        }

        public string? SignatureCheckedFor
        {
            get; private set;
        }

        public IReadOnlyList<string> LogEntries => _logger.Entries;

        public async Task<(AppUser User, byte[] Passkey)> AddUserWithPasskeyAsync(string userName, string email)
        {
            var user = await _store.AddUserAsync(userName, email, "SignInTest!234");
            var credentialId = Guid.CreateVersion7().ToByteArray();
            _store.Context.Fido2Credentials.Add(new Fido2Credential
            {
                UserId = user.Id,
                TenantId = user.TenantId,
                CredentialId = credentialId,
                UserHandle = Encoding.UTF8.GetBytes(user.Id),
                PublicKey = [1, 2, 3],
                CredType = "public-key",
                RegDate = DateTimeOffset.UnixEpoch,
                CreatedBy = user.Id
            });

            await SaveAsync();
            return (user, credentialId);
        }

        public Task<int> SaveAsync()
        {
            return _store.Context.SaveChangesAsync();
        }

        public void FailSignatureCheckWith(Exception exception)
        {
            _passkeys.MakeAssertionAsync(Arg.Any<AppUser>(), Arg.Any<JsonElement>(), Arg.Any<JsonElement>(),
                Arg.Any<byte[]>(), Arg.Any<uint>(), Arg.Any<CancellationToken>()).ThrowsAsync(exception);
        }

        public Task<AppResponse<PasskeyLoginOptionsResponse>> RequestOptionsAsync(string typed)
        {
            // Start from nothing tracked, as a request does, so the handlers must load what they need.
            _store.Context.ChangeTracker.Clear();
            return _requestOptions.Handle(new RequestPasskeyLoginOptionsCommand(typed), CancellationToken.None);
        }

        public Task<AppResponse<LoginResponse>> SignInAsync(string typed, byte[] passkey)
        {
            _store.Context.ChangeTracker.Clear();
            var assertion = JsonSerializer.SerializeToElement(new
            {
                id = WebEncoders.Base64UrlEncode(passkey)
            });

            return _login.Handle(new LoginWithPasskeyCommand(typed, Guid.CreateVersion7(), assertion), CancellationToken.None);
        }

        public void AssertRefused(AppResponse<PasskeyLoginOptionsResponse> options, AppResponse<LoginResponse> signIn)
        {
            Assert.False(options.IsSuccess);
            Assert.Equal(Refused, options.Message);
            Assert.Null(OptionsIssuedFor);
            Assert.False(signIn.IsSuccess);
            Assert.Equal(Refused, signIn.Message);
            Assert.Null(SignatureCheckedFor);
        }

        public void Dispose()
        {
            _store.Dispose();
        }
    }

    private sealed class CapturingLogger : ILogger<LoginWithPasskey>
    {
        public List<string> Entries { get; } = [];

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
            Entries.Add($"{formatter(state, exception)} {exception}");
        }
    }
}
