using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using ST.Domain.Features.IAM.Contracts;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Features.IAM.Users.Contracts.Implementations.Services;
using ST.Persistence.Features.IAM.DataContext;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.ApiTests;

/// <summary>
/// Sign-in exchange codes are redeemed straight after the callback and stay short-lived. Connection tickets have to
/// survive a real provider sign-in with password and MFA; a two-minute ticket expired in practice.
/// </summary>
[Collection("Starter API")]
public sealed class SsoCodeLifetimeTests(StarterTemplateWebApplicationFactory factory)
{
    private static readonly DateTimeOffset Start = new(2026, 12, 4, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ConnectionTicketsOutliveAProviderSignInWhileExchangeCodesStayShort()
    {
        var workspace = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(workspace);
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IWorkspaceTenantOverride>().TenantId = workspace;
        var clock = new SettableClock(Start);
        var store = new SsoCodeStore(
            scope.ServiceProvider.GetRequiredService<IamDBContext>(),
            scope.ServiceProvider.GetRequiredService<IIamUnitOfWork>(),
            scope.ServiceProvider.GetRequiredService<ICurrentTenantProvider>(),
            scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>(),
            clock);
        var user = await CreateUserAsync(scope.ServiceProvider, workspace);

        Assert.Equal(TimeSpan.FromMinutes(2), SsoCodeStore.LifetimeFor(null));
        Assert.Equal(TimeSpan.FromMinutes(10), SsoCodeStore.LifetimeFor("EntraId"));

        // A connection ticket still works after a slow provider sign-in, once, for its own provider only.
        var ticket = await store.IssueAsync(user, "EntraId", CancellationToken.None);
        clock.Now = Start.AddMinutes(9);
        Assert.Null(await store.ConsumeAsync(ticket, "Google", CancellationToken.None));
        Assert.Null(await store.ConsumeAsync(ticket, null, CancellationToken.None));
        Assert.Equal(user.Id, (await store.ConsumeAsync(ticket, "EntraId", CancellationToken.None))?.Id);
        Assert.Null(await store.ConsumeAsync(ticket, "EntraId", CancellationToken.None));

        clock.Now = Start;
        var stale = await store.IssueAsync(user, "EntraId", CancellationToken.None);
        clock.Now = Start.AddMinutes(10);
        Assert.Null(await store.ConsumeAsync(stale, "EntraId", CancellationToken.None));

        // Exchange codes keep their two-minute lifetime.
        clock.Now = Start;
        var code = await store.IssueAsync(user, null, CancellationToken.None);
        clock.Now = Start.AddMinutes(1);
        Assert.Equal(user.Id, (await store.ConsumeAsync(code, null, CancellationToken.None))?.Id);

        clock.Now = Start;
        var expired = await store.IssueAsync(user, null, CancellationToken.None);
        clock.Now = Start.AddMinutes(3);
        Assert.Null(await store.ConsumeAsync(expired, null, CancellationToken.None));
    }

    private static async Task<AppUser> CreateUserAsync(IServiceProvider services, Guid workspace)
    {
        var name = $"sso-code-{Guid.CreateVersion7():N}";
        var user = AppUser.CreateSystemUser(DateTimeOffset.UnixEpoch, workspace, name, name + "@example.test", "test");
        user.IsActive = true;
        user.EmailConfirmed = true;
        Assert.True((await services.GetRequiredService<UserManager<AppUser>>().CreateAsync(user)).Succeeded);
        return user;
    }

    private sealed class SettableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow()
        {
            return Now;
        }
    }
}
