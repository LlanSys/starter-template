using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using MediatR;
using ST.Application.Features.IAM.Users.Commands;
using ST.Application.Features.IAM.Users.Queries;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.ApiTests;

/// <summary>
/// Accepting an ordinary account invitation with Microsoft or Google: the invitation link proves the person was
/// invited, the provider must prove the same email, and the link is used up once the identity is connected.
/// </summary>
[Collection("Starter API")]
public sealed class AccountInvitationWithProviderTests(StarterTemplateWebApplicationFactory factory)
{
    private const string Google = ExternalSignInProviders.Google;

    [Fact]
    public async Task AcceptingWithAProviderConnectsTheIdentityConfirmsTheEmailAndUsesUpTheLink()
    {
        var workspace = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(workspace);
        var (userId, token) = await InviteAsync(workspace, $"ada-{workspace:N}@example.test");
        var key = $"key-{workspace:N}";

        Assert.True((await SendAsync(workspace, new InspectAccountInvitationQuery(userId, token))).IsSuccess);

        // A different proven email is refused and leaves the link usable.
        Assert.False((await SendAsync(workspace, new AcceptAccountInvitationWithProviderCommand(
            userId, token, Google, key, "someone.else@example.test"))).IsSuccess);

        Assert.True((await SendAsync(workspace, new InspectAccountInvitationQuery(userId, token))).IsSuccess);

        var accepted = await SendAsync(workspace, new AcceptAccountInvitationWithProviderCommand(
            userId, token, Google, key, $"ADA-{workspace:N}@example.test"));

        Assert.True(accepted.IsSuccess, accepted.Message);
        Assert.False(string.IsNullOrWhiteSpace(accepted.Data));

        await using (var scope = Scope(workspace))
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var account = await users.FindByLoginAsync(Google, key);
            Assert.Equal(userId, account?.Id);
            Assert.True(account!.EmailConfirmed);
        }

        Assert.False((await SendAsync(workspace, new InspectAccountInvitationQuery(userId, token))).IsSuccess);
        Assert.False((await SendAsync(workspace, new AcceptAccountInvitationWithProviderCommand(
            userId, token, Google, key, $"ada-{workspace:N}@example.test"))).IsSuccess);
    }

    [Fact]
    public async Task AnInvitationFromAnotherWorkspaceIsRefused()
    {
        var workspace = Guid.CreateVersion7();
        var other = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(workspace);
        await factory.RegisterTenantAsync(other);
        var (userId, token) = await InviteAsync(workspace, $"grace-{workspace:N}@example.test");

        Assert.False((await SendAsync(other, new InspectAccountInvitationQuery(userId, token))).IsSuccess);
        Assert.False((await SendAsync(other, new AcceptAccountInvitationWithProviderCommand(
            userId, token, Google, $"key-{other:N}", $"grace-{workspace:N}@example.test"))).IsSuccess);
    }

    private async Task<(string UserId, string Token)> InviteAsync(Guid workspace, string email)
    {
        await using var scope = Scope(workspace);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = AppUser.CreateAccount(DateTimeOffset.UnixEpoch, workspace, $"invited-{workspace:N}", "Ada", "Example", email, null, "fixture");
        user.IsActive = true;
        Assert.True((await users.CreateAsync(user)).Succeeded);

        var token = await users.GenerateUserTokenAsync(user, TokenOptions.DefaultProvider, $"AccountInvitation:{workspace:D}:{user.Email}");
        return (user.Id, token);
    }

    private AsyncServiceScope Scope(Guid workspace)
    {
        var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IWorkspaceTenantOverride>().TenantId = workspace;
        return scope;
    }

    private async Task<ST.SharedKernel.Dtos.Common.AppResponse<TResponse>> SendAsync<TResponse>(Guid workspace,
        IRequest<ST.SharedKernel.Dtos.Common.AppResponse<TResponse>> request)
    {
        await using var scope = Scope(workspace);
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request);
    }
}
