using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using ST.SharedKernel.Features.Shared.Common.Enums;
using ST.UI.Blazor.Components.Security;
using ST.UI.Blazor.Features.IAM.Users.Contracts.Implementations;
using ST.UI.Blazor.Features.IAM.Users.Contracts.Interfaces;

namespace ST.Tests.Architecture;

/// <summary>
/// Protected pages authorize against the identity Blazor was last told about. A stale or wrongly dropped identity sends a
/// signed-in user through the sign-in page, which returns them to the dashboard instead of the page they asked for.
/// </summary>
public sealed class SessionIdentityTests
{
    private static readonly CurrentUserResponse User =
        new("user-1", Guid.Empty, "ada", "ada@example.test", "Ada", "Test", "", true, true, true, null, ["Teller"]);

    [Fact]
    public async Task Pages_Learn_About_Sign_In_And_Sign_Out_Without_A_Reload()
    {
        var (session, _) = CreateSession();
        using var __ = session;
        await session.InitializeAsync();
        using var provider = new CustomAuthenticationStateProvider(session);

        // Blazor caches this anonymous identity while the sign-in page is open.
        Assert.False((await provider.GetAuthenticationStateAsync()).User.Identity!.IsAuthenticated);
        bool? announced = null;
        provider.AuthenticationStateChanged += async state => announced = (await state).User.Identity!.IsAuthenticated;

        await session.RefreshAsync();
        Assert.True(announced);

        await session.SignOutAsync();
        Assert.False(announced);
    }

    [Theory]
    [InlineData(ErrorType.DependencyUnavailable, true)]
    [InlineData(ErrorType.Unexpected, true)]
    [InlineData(ErrorType.Unauthorized, false)]
    [InlineData(ErrorType.Forbidden, false)]
    [InlineData(ErrorType.BusinessRule, false)]
    public async Task Only_A_Service_Failure_Keeps_The_User_When_The_Session_Check_Fails(ErrorType failure, bool staysSignedIn)
    {
        var (session, service) = CreateSession();
        using var _ = session;
        await session.RefreshAsync();
        Assert.True(session.IsAuthenticated);

        service.CurrentUser = AppResponses.Failure<CurrentUserResponse>(new AppError(failure, "TEST", "Failed."));
        await session.RefreshAsync();

        Assert.Equal(staysSignedIn, session.IsAuthenticated);
    }

    private static (AuthSession Session, FakeService Service) CreateSession()
    {
        var service = DispatchProxy.Create<IAuthService, FakeService>();
        var storage = DispatchProxy.Create<ITokenStorage, FakeService>();
        var fake = (FakeService)(object)service;
        fake.CurrentUser = AppResponses.Success(User);
        return (new AuthSession(service, storage, NullLogger<AuthSession>.Instance), fake);
    }

    public class FakeService : DispatchProxy
    {
        public AppResponse<CurrentUserResponse>? CurrentUser
        {
            get; set;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            return targetMethod?.Name switch
            {
                nameof(IAuthService.GetCurrentUserAsync) => Task.FromResult(CurrentUser!),
                nameof(IAuthService.LogoutAsync) => Task.FromResult(AppResponses.Success(true)),
                nameof(ITokenStorage.GetAsync) => Task.FromResult<(string?, string?, string?)>((null, null, null)),
                nameof(ITokenStorage.ClearAsync) => Task.FromResult(true),
                _ => throw new NotSupportedException(targetMethod?.Name)
            };
        }
    }
}
