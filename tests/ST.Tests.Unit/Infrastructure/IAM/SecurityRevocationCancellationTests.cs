using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using ST.Application.Features.IAM.Users.Commands;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.Users.Contracts.Repositories;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using RefreshTokenHandler = ST.Infrastructure.Features.IAM.AspNetCoreIdentity.CommandHandlers.RefreshToken;
using StoredRefreshToken = ST.Domain.Features.IAM.Users.Entities.RefreshToken;

namespace ST.Tests.Unit.Infrastructure.IAM;

/// <summary>
/// Revoking tokens is security work that must finish once started. A client that disconnects (a cancelled request token)
/// must not leave a signed-out user's tokens valid or a replayed refresh token's family alive.
/// </summary>
public sealed class SecurityRevocationCancellationTests
{
    private const string UserId = "user-1";
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-18T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

    private readonly IIamUnitOfWork _unit = Substitute.For<IIamUnitOfWork>();
    private readonly ITokenRepository _tokens = Substitute.For<ITokenRepository>();
    private readonly List<CancellationToken> _seen = [];
    private readonly CancellationTokenSource _clientDisconnected = new();

    public SecurityRevocationCancellationTests()
    {
        _unit.TokenRepository.Returns(_tokens);
        _unit.ExecuteInTransactionWithRetryAsync(Arg.Any<Func<Task<bool>>>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _seen.Add(call.ArgAt<CancellationToken>(3));
                return call.Arg<Func<Task<bool>>>()();
            });
        _unit.CompleteAsync(Arg.Any<CancellationToken>()).Returns(call =>
        {
            _seen.Add(call.Arg<CancellationToken>());
            return Task.FromResult(1);
        });
        _clientDisconnected.Cancel();
    }

    [Fact]
    public async Task Logout_revokes_the_users_tokens_even_when_the_client_has_disconnected()
    {
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        http.HttpContext!.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, UserId)], "test"));
        var handler = new Logout(new QuietSignInManager(http), http, Substitute.For<ISessionService>(), _unit,
            Substitute.For<MediatR.IPublisher>(), NullLogger<Logout>.Instance, new FixedTime());

        await handler.Handle(new LogoutCommand(), _clientDisconnected.Token);

        await _tokens.Received(1).RevokeAllUserTokensAsync(UserId, "User signed out", Arg.Any<string?>());
        Assert.NotEmpty(_seen);
        Assert.All(_seen, token => Assert.False(token.CanBeCanceled));
    }

    [Fact]
    public async Task A_replayed_refresh_token_revokes_every_token_even_when_the_client_has_disconnected()
    {
        var used = StoredRefreshToken.Create(Now.AddDays(-1), UserId, "stored-token", Now.AddDays(1), UserId);
        used.MarkAsUsed(Now.AddHours(-1));
        var handler = BuildRefreshHandler(used);

        var response = await handler.Handle(
            new RefreshTokenCommand(new RefreshTokenRequest("access", "stored-token")), _clientDisconnected.Token);

        Assert.Equal("Refresh token has already been used", response.Message);
        await _tokens.Received(1).RevokeAllUserTokensAsync(UserId, "Token reuse detected");
        Assert.NotEmpty(_seen);
        Assert.All(_seen, token => Assert.False(token.CanBeCanceled));
    }

    [Fact]
    public async Task An_expired_refresh_token_is_revoked_even_when_the_client_has_disconnected()
    {
        var expired = StoredRefreshToken.Create(Now.AddDays(-9), UserId, "stored-token", Now.AddDays(-1), UserId);
        var handler = BuildRefreshHandler(expired);

        var response = await handler.Handle(
            new RefreshTokenCommand(new RefreshTokenRequest("access", "stored-token")), _clientDisconnected.Token);

        Assert.Equal("Refresh token has expired", response.Message);
        await _tokens.Received(1).RevokeRefreshTokenAsync(expired, "Token expired");
        Assert.NotEmpty(_seen);
        Assert.All(_seen, token => Assert.False(token.CanBeCanceled));
    }

    private RefreshTokenHandler BuildRefreshHandler(StoredRefreshToken stored)
    {
        var users = Substitute.For<UserManager<AppUser>>(
            Substitute.For<IUserStore<AppUser>>(), null, null, null, null, null, null, null, null);
        var user = AppUser.CreateAccount(
            Now.AddYears(-1), Guid.Parse("0194f700-0000-7000-8000-0000000000c1"), "ada", "Ada", "Wanjiru", "ada@example.test", null, "seed");
        user.IsActive = true;
        users.FindByIdAsync(UserId).Returns(user);
        var jwt = Substitute.For<IJwtService>();
        jwt.GetPrincipalFromToken("access", false).Returns(new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, UserId), new Claim("session_id", Guid.NewGuid().ToString())], "test")));
        var sessions = Substitute.For<ISessionService>();
        sessions.IsSessionValidAsync(Arg.Any<string>(), UserId, Arg.Any<CancellationToken>()).Returns(AppResponses.Success("ok", true));
        _tokens.GetRefreshTokenAsync("stored-token", UserId).Returns(stored);

        return new RefreshTokenHandler(users, _unit, jwt, Substitute.For<IClaimsService>(), sessions,
            new HttpContextAccessor { HttpContext = new DefaultHttpContext() }, Options.Create(new JwtSettings()),
            new FixedTime(), NullLogger<RefreshTokenHandler>.Instance);
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class QuietSignInManager(IHttpContextAccessor http)
        : SignInManager<AppUser>(
            Substitute.For<UserManager<AppUser>>(Substitute.For<IUserStore<AppUser>>(), null, null, null, null, null, null, null, null),
            http, Substitute.For<IUserClaimsPrincipalFactory<AppUser>>(), Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            NullLogger<SignInManager<AppUser>>.Instance, Substitute.For<Microsoft.AspNetCore.Authentication.IAuthenticationSchemeProvider>(),
            Substitute.For<IUserConfirmation<AppUser>>())
    {
        public override Task SignOutAsync() => Task.CompletedTask;
    }
}
