using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ST.Application.Features.IAM.ExternalSignIn.Commands;
using ST.Application.Features.IAM.Users.Commands;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Features.IAM.Users.Enums;
using ST.Domain.Shared.Contracts.Common;
using ST.Persistence.Features.ControlPlane.DataContext;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.ExternalSignIn;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.ApiTests;

/// <summary>
/// Just-in-time accounts (delivery step 4): a binding set to auto-join creates an account on first sign-in, through
/// normal admission, with a low-privilege role, only for a proven email and never by matching an existing email.
/// </summary>
[Collection("Starter API")]
public sealed class SignInAutoJoinTests(StarterTemplateWebApplicationFactory factory)
{
    private const string Bindings = "/api/v1/iam/sign-in/bindings";
    private const string Google = ExternalSignInProviders.Google;
    private const string ManagePermissions = $"{SignInPermissions.View},{SignInPermissions.Manage},users.manage_roles";

    [Fact]
    public async Task AdministratorsChooseOnlyLowPrivilegeRolesTheyCouldAssign()
    {
        await using var host = HostWithLinks();
        var (workspace, domain) = await BoundWorkspaceAsync(host);
        var member = await CreateRoleAsync(workspace, "Member");
        var helper = await CreateRoleAsync(workspace, "Helper", "users.create");
        var binding = Assert.Single((await ListAsync(workspace)).Bindings);
        Assert.False(binding.AutoJoin);

        using var manager = Client(workspace, ManagePermissions, mfa: true);
        var roles = await manager.GetFromJsonAsync<AppResponse<List<SignInAutoJoinRoleResponse>>>($"{Bindings}/auto-join-roles");
        Assert.Contains(roles!.Data!, role => role == new SignInAutoJoinRoleResponse(member, "Member"));
        Assert.DoesNotContain(roles.Data!, role => role.Id == helper);

        Assert.False((await ConfigureAsync(manager, binding.Id, true, helper)).IsSuccessStatusCode);
        Assert.False((await ConfigureAsync(manager, binding.Id, true, null)).IsSuccessStatusCode);

        // Without the right to assign roles, an administrator can't pick one for new accounts either.
        using var limited = Client(workspace, $"{SignInPermissions.View},{SignInPermissions.Manage}", mfa: true);
        Assert.Empty((await limited.GetFromJsonAsync<AppResponse<List<SignInAutoJoinRoleResponse>>>($"{Bindings}/auto-join-roles"))!.Data!);
        Assert.False((await ConfigureAsync(limited, binding.Id, true, member)).IsSuccessStatusCode);

        // Changes need an MFA session, like every other binding change.
        using var noMfa = Client(workspace, ManagePermissions, mfa: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await ConfigureAsync(noMfa, binding.Id, true, member)).StatusCode);

        Assert.True((await ConfigureAsync(manager, binding.Id, true, member)).IsSuccessStatusCode);
        var listed = Assert.Single((await ListAsync(workspace)).Bindings);
        Assert.True(listed.AutoJoin);
        Assert.Equal("Member", listed.AutoJoinRoleName);
        Assert.Equal(domain, listed.DirectoryLabel);

        Assert.True((await ConfigureAsync(manager, binding.Id, false, member)).IsSuccessStatusCode);
        listed = Assert.Single((await ListAsync(workspace)).Bindings);
        Assert.False(listed.AutoJoin);
        Assert.Null(listed.AutoJoinRoleId);
    }

    [Fact]
    public async Task FirstSignInCreatesALinkedLowPrivilegeAccountOnlyWhenAllowed()
    {
        await using var host = HostWithLinks();
        var (workspace, domain) = await BoundWorkspaceAsync(host);
        var member = await CreateRoleAsync(workspace, "Member");
        var binding = Assert.Single((await ListAsync(workspace)).Bindings);
        var email = $"ada-{workspace:N}@{domain}";

        // Invite-only (the default): no account is created.
        var refused = await SignInAsync(workspace, "google-sub-1", domain, email);
        Assert.False(refused.IsSuccess);
        Assert.False(ExternalSignInErrors.IsAutoJoinError(refused.Error?.Code));

        using var manager = Client(workspace, ManagePermissions, mfa: true);
        Assert.True((await ConfigureAsync(manager, binding.Id, true, member)).IsSuccessStatusCode);

        // The email must be proven by the provider.
        Assert.Equal(ExternalSignInErrors.UnprovenEmail, (await SignInAsync(workspace, "google-sub-1", domain, null)).Error?.Code);

        // Another directory gets nothing, even with a proven email.
        var other = await SignInAsync(workspace, "google-sub-9", "elsewhere.example", $"eve-{workspace:N}@elsewhere.example");
        Assert.False(other.IsSuccess);
        Assert.False(ExternalSignInErrors.IsAutoJoinError(other.Error?.Code));

        var joined = await SignInAsync(workspace, "google-sub-1", domain.ToUpperInvariant(), email);
        Assert.True(joined.IsSuccess, joined.Message);
        Assert.False(string.IsNullOrEmpty(joined.Data));

        await using (var scope = Scope(workspace))
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var account = await users.FindByLoginAsync(Google, Key(workspace, "google-sub-1"));
            Assert.NotNull(account);
            Assert.Equal(workspace, account.TenantId);
            Assert.Equal(AccountKind.Human, account.Kind);
            Assert.True(account.IsActive && account.EmailConfirmed);
            Assert.Equal(email, account.Email);
            Assert.Equal(("Ada", "Lovelace"), (account.FirstName, account.LastName));
            Assert.Equal(["Member"], await users.GetRolesAsync(account));
        }

        // The next sign-in finds the linked account instead of creating another.
        Assert.True((await SignInAsync(workspace, "google-sub-1", domain, email)).IsSuccess);

        // A different identity with the same email is never linked to the existing account.
        Assert.Equal(ExternalSignInErrors.ExistingAccount, (await SignInAsync(workspace, "google-sub-2", domain, email)).Error?.Code);

        await using (var scope = Scope(workspace))
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            Assert.Null(await users.FindByLoginAsync(Google, Key(workspace, "google-sub-2")));
            Assert.Equal(1, await users.Users.CountAsync(account => account.TenantId == workspace));
        }
    }

    [Fact]
    public async Task AutoJoinRespectsSeatsAndRolesThatBecomeAdministrative()
    {
        await using var host = HostWithLinks();
        var (workspace, domain) = await BoundWorkspaceAsync(host);
        var member = await CreateRoleAsync(workspace, "Member");
        var binding = Assert.Single((await ListAsync(workspace)).Bindings);
        using var manager = Client(workspace, ManagePermissions, mfa: true);
        Assert.True((await ConfigureAsync(manager, binding.Id, true, member)).IsSuccessStatusCode);

        Assert.True((await SignInAsync(workspace, "seat-1", domain, $"first-{workspace:N}@{domain}")).IsSuccess);
        await SetSeatsAsync(workspace, 1);
        Assert.Equal(ExternalSignInErrors.Seats, (await SignInAsync(workspace, "seat-2", domain, $"second-{workspace:N}@{domain}")).Error?.Code);

        // A role that gains an administrative permission after it was chosen stops creating accounts.
        await SetSeatsAsync(workspace, 100);
        await using (var scope = Scope(workspace))
        {
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            var role = await roles.FindByIdAsync(member);
            Assert.True((await roles.AddClaimAsync(role!, new System.Security.Claims.Claim("permission", "roles.edit"))).Succeeded);
        }

        var promoted = await SignInAsync(workspace, "seat-3", domain, $"third-{workspace:N}@{domain}");
        Assert.False(promoted.IsSuccess);
        Assert.False(ExternalSignInErrors.IsAutoJoinError(promoted.Error?.Code));

        await using var check = Scope(workspace);
        Assert.Null(await check.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByLoginAsync(Google, Key(workspace, "seat-3")));
    }

    private async Task<(Guid Workspace, string Domain)> BoundWorkspaceAsync(WebApplicationFactory<Program> host)
    {
        var workspace = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(workspace);
        var domain = $"join-{workspace:N}.example";
        var link = await SendAsync(host, workspace, new RequestSignInBindingCommand(Google));
        var ticket = QueryHelpers.ParseQuery(new Uri(link.Data!.Link).Query)["ticket"].ToString();
        Assert.True((await SendAsync(host, workspace, new CompleteSignInBindingCommand(ticket, Google, domain, domain, null))).IsSuccess);
        return (workspace, domain);
    }

    private Task<AppResponse<string>> SignInAsync(Guid workspace, string subject, string directory, string? verifiedEmail)
    {
        return SendAsync(factory, workspace, new ProcessSsoLoginCommand(Google, Key(workspace, subject), null, null,
            verifiedEmail, directory, "Ada", "Lovelace", "Ada Lovelace"));
    }

    private static string Key(Guid workspace, string subject)
    {
        return $"key-{workspace:N}-{subject}";
    }

    private async Task<SignInBindingsResponse> ListAsync(Guid workspace)
    {
        return (await SendAsync(factory, workspace,
            new ST.Application.Features.IAM.ExternalSignIn.Queries.GetSignInBindingsQuery())).Data!;
    }

    private async Task<string> CreateRoleAsync(Guid workspace, string name, params string[] permissions)
    {
        await using var scope = Scope(workspace);
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
        var role = new AppRole { Name = name, TenantId = workspace };
        Assert.True((await roles.CreateAsync(role)).Succeeded);

        foreach (var permission in permissions)
        {
            Assert.True((await roles.AddClaimAsync(role, new System.Security.Claims.Claim("permission", permission))).Succeeded);
        }

        return role.Id;
    }

    private async Task SetSeatsAsync(Guid workspace, int seats)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var plane = scope.ServiceProvider.GetRequiredService<ControlPlaneDBContext>();
        var tenant = await plane.Tenants.SingleAsync(item => item.Id == workspace);
        tenant.MaxUsers = seats;
        await plane.SaveChangesAsync();
    }

    private static Task<HttpResponseMessage> ConfigureAsync(HttpClient client, Guid bindingId, bool autoJoin, string? roleId)
    {
        return client.PutAsJsonAsync($"{Bindings}/{bindingId}/account-creation", new ConfigureSignInAccountCreationRequest(autoJoin, roleId));
    }

    private WebApplicationFactory<Program> HostWithLinks()
    {
        return factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ExternalSignIn:PublicApiOrigin"] = "https://api.example.test",
                ["ExternalSignIn:ClientOrigins:0"] = "https://app.example.test"
            })));
    }

    private AsyncServiceScope Scope(Guid workspace)
    {
        var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IWorkspaceTenantOverride>().TenantId = workspace;
        return scope;
    }

    private static async Task<TResponse> SendAsync<TResponse>(WebApplicationFactory<Program> host, Guid workspace,
        IRequest<TResponse> request)
    {
        await using var scope = host.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IWorkspaceTenantOverride>().TenantId = workspace;
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request);
    }

    private HttpClient Client(Guid tenant, string permissions, bool mfa)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.AuthenticationScheme);
        client.DefaultRequestHeaders.Add("X-Test-UserId", Guid.CreateVersion7().ToString());
        client.DefaultRequestHeaders.Add("X-Test-TenantId", tenant.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Permissions", permissions);

        if (mfa)
        {
            client.DefaultRequestHeaders.Add("X-Test-Mfa", "true");
        }

        return client;
    }
}
