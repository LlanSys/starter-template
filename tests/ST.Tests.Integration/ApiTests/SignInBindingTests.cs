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
using ST.Application.Features.IAM.ExternalSignIn.Contracts.Interfaces;
using ST.Application.Features.IAM.ExternalSignIn.Queries;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Persistence.Features.IAM.DataContext;
using ST.SharedKernel.Features.ControlPlane;
using ST.SharedKernel.Features.IAM.ExternalSignIn;
using ST.SharedKernel.Features.IAM.ExternalSignIn.Dtos;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.ApiTests;

/// <summary>
/// Workspace directory bindings for multi-tenant sign-in (delivery step 2): single-use links, a signed directory,
/// one directory per workspace, and platform release. Enforcement stays off by default.
/// </summary>
[Collection("Starter API")]
public sealed class SignInBindingTests(StarterTemplateWebApplicationFactory factory)
{
    private const string Bindings = "/api/v1/iam/sign-in/bindings";
    private const string ClientOrigin = "https://app.example.test";

    [Fact]
    public async Task BindingLinksAreSingleUseAndBindOnlyTheSignedDirectory()
    {
        await using var host = HostWithLinks();
        var workspace = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(workspace);
        var domain = $"bind-{workspace:N}.example";
        var directory = Guid.CreateVersion7().ToString("D");

        var googleTicket = await RequestTicketAsync(host, workspace, ExternalSignInProviders.Google);
        Assert.Equal(ExternalSignInProviders.Google, (await SendAsync(host, workspace, new InspectSignInBindingRequestQuery(googleTicket))).Data);
        Assert.True((await CompleteAsync(host, workspace, googleTicket, ExternalSignInProviders.Google, domain, null)).IsSuccess);
        Assert.False((await CompleteAsync(host, workspace, googleTicket, ExternalSignInProviders.Google, domain, null)).IsSuccess);
        Assert.False((await SendAsync(host, workspace, new InspectSignInBindingRequestQuery(googleTicket))).IsSuccess);

        // Microsoft: the unsigned consent reply must agree with the signed token's directory.
        var microsoftTicket = await RequestTicketAsync(host, workspace, ExternalSignInProviders.Microsoft);
        Assert.False((await CompleteAsync(host, workspace, microsoftTicket, ExternalSignInProviders.Microsoft, directory, null)).IsSuccess);
        Assert.False((await CompleteAsync(host, workspace, microsoftTicket, ExternalSignInProviders.Microsoft, directory,
            Guid.CreateVersion7().ToString("D"))).IsSuccess);
        Assert.True((await CompleteAsync(host, workspace, microsoftTicket, ExternalSignInProviders.Microsoft,
            directory.ToUpperInvariant(), directory)).IsSuccess);

        // A ticket from one provider can't complete the other.
        var mismatched = await RequestTicketAsync(host, workspace, ExternalSignInProviders.Google);
        Assert.False((await CompleteAsync(host, workspace, mismatched, ExternalSignInProviders.Microsoft, directory, directory)).IsSuccess);

        var listed = (await SendAsync(host, workspace, new GetSignInBindingsQuery())).Data!;
        Assert.Equal([ExternalSignInProviders.Microsoft, ExternalSignInProviders.Google],
            listed.Bindings.Select(binding => binding.Provider).Order(StringComparer.Ordinal));
        Assert.Contains(listed.Bindings, binding => binding.DirectoryLabel == domain);
        Assert.Single(listed.PendingRequests);

        await using var scope = host.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IWorkspaceTenantOverride>().TenantId = workspace;
        var policy = scope.ServiceProvider.GetRequiredService<ISignInDirectoryPolicy>();
        Assert.True(await policy.HasBindingAsync(ExternalSignInProviders.Google, CancellationToken.None));
        Assert.True(await policy.IsBoundAsync(ExternalSignInProviders.Google, domain.ToUpperInvariant(), CancellationToken.None));
        Assert.True(await policy.IsBoundAsync(ExternalSignInProviders.Microsoft, directory, CancellationToken.None));
        Assert.False(await policy.IsBoundAsync(ExternalSignInProviders.Microsoft, Guid.CreateVersion7().ToString("D"), CancellationToken.None));
    }

    [Fact]
    public async Task ADirectoryBelongsToOneWorkspaceUntilRemovedOrReleased()
    {
        await using var host = HostWithLinks();
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(first);
        await factory.RegisterTenantAsync(second);
        var domain = $"shared-{first:N}.example";

        Assert.True((await CompleteAsync(host, first, await RequestTicketAsync(host, first, ExternalSignInProviders.Google),
            ExternalSignInProviders.Google, domain, null)).IsSuccess);

        var taken = await CompleteAsync(host, second, await RequestTicketAsync(host, second, ExternalSignInProviders.Google),
            ExternalSignInProviders.Google, domain, null);
        Assert.False(taken.IsSuccess);
        Assert.Equal("SIGN_IN_DIRECTORY_TAKEN", taken.Error?.Code);
        Assert.DoesNotContain(first.ToString(), taken.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        var firstBinding = Assert.Single((await SendAsync(host, first, new GetSignInBindingsQuery())).Data!.Bindings);
        Assert.True((await SendAsync(host, first, new RemoveSignInBindingCommand(firstBinding.Id))).IsSuccess);

        Assert.True((await CompleteAsync(host, second, await RequestTicketAsync(host, second, ExternalSignInProviders.Google),
            ExternalSignInProviders.Google, domain, null)).IsSuccess);

        // Platform staff release the second workspace's binding, recording why.
        var secondBinding = Assert.Single((await SendAsync(host, Tenant.PlatformTenantId,
            new GetWorkspaceSignInBindingsQuery(second))).Data!.Bindings);
        Assert.True((await SendAsync(host, Tenant.PlatformTenantId,
            new ReleaseSignInBindingCommand(second, secondBinding.Id, "Domain claimed by the wrong workspace"))).IsSuccess);
        Assert.False((await SendAsync(host, Tenant.PlatformTenantId,
            new ReleaseSignInBindingCommand(first, secondBinding.Id, "Wrong workspace for this binding"))).IsSuccess);

        await using var scope = host.Services.CreateAsyncScope();
        var iam = scope.ServiceProvider.GetRequiredService<IamDBContext>();
        var released = await iam.WorkspaceSignInBindings.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(binding => binding.Id == secondBinding.Id);
        Assert.True(released.IsDeleted);
        Assert.Equal("Domain claimed by the wrong workspace", released.ReleaseReason);
        Assert.Empty((await SendAsync(host, second, new GetSignInBindingsQuery())).Data!.Bindings);
    }

    [Fact]
    public async Task RevokedLinksCanNotBeUsed()
    {
        await using var host = HostWithLinks();
        var workspace = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(workspace);
        var link = (await SendAsync(host, workspace, new RequestSignInBindingCommand(ExternalSignInProviders.Google))).Data!;

        Assert.StartsWith("https://api.example.test/api/v1/iam/auth/sso/bind?workspace=", link.Link, StringComparison.Ordinal);
        Assert.True((await SendAsync(host, workspace, new RevokeSignInBindingRequestCommand(link.RequestId))).IsSuccess);
        Assert.False((await SendAsync(host, workspace, new InspectSignInBindingRequestQuery(Ticket(link)))).IsSuccess);
        Assert.False((await CompleteAsync(host, workspace, Ticket(link), ExternalSignInProviders.Google, "revoked.example", null)).IsSuccess);
        Assert.Empty((await SendAsync(host, workspace, new GetSignInBindingsQuery())).Data!.PendingRequests);
    }

    [Fact]
    public async Task AdministrationNeedsPermissionsMfaAndPlatformAuthority()
    {
        var workspace = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(workspace);

        using var viewer = Client(workspace, SignInPermissions.View);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync(Bindings)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"{Bindings}/requests",
            new CreateSignInBindingRequest(ExternalSignInProviders.Google))).StatusCode);

        using var outsider = Client(workspace, "users.view");
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(Bindings)).StatusCode);

        // The test sign-in carries no MFA claim, so changes are refused even with the permission.
        using var manager = Client(workspace, $"{SignInPermissions.View},{SignInPermissions.Manage}");
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync($"{Bindings}/requests",
            new CreateSignInBindingRequest(ExternalSignInProviders.Google))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.DeleteAsync($"{Bindings}/{Guid.CreateVersion7()}")).StatusCode);

        var release = $"/api/v1/control-plane/tenants/{workspace}/sign-in-bindings/{Guid.CreateVersion7()}/release";
        using var tenantAdmin = Client(workspace, PlatformPermissions.ReleaseSignInBinding);
        Assert.Equal(HttpStatusCode.Forbidden, (await tenantAdmin.PostAsJsonAsync(release,
            new ReleaseSignInBindingRequest("Not platform staff at all"))).StatusCode);

        using var staff = await StaffClientAsync(PlatformPermissions.ReleaseSignInBinding);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.PostAsJsonAsync(release,
            new ReleaseSignInBindingRequest("Binding that does not exist"))).StatusCode);
    }

    [Fact]
    public async Task AnonymousBindingEndpointsRefuseBadLinksAndTamperedState()
    {
        var workspace = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(workspace);
        await using var host = HostWithLinks();
        using var anonymous = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var unknownWorkspace = await anonymous.GetAsync(
            $"/api/v1/iam/auth/sso/bind?workspace={Guid.CreateVersion7()}&ticket={new string('A', 43)}");
        Assert.Equal(HttpStatusCode.BadRequest, unknownWorkspace.StatusCode);

        // The outcome goes to the result page on the configured client origin, never revealing directory details.
        using var badTicket = await anonymous.GetAsync($"/api/v1/iam/auth/sso/bind?workspace={workspace}&ticket={new string('A', 43)}");
        Assert.Equal(HttpStatusCode.Redirect, badTicket.StatusCode);
        Assert.Equal($"{ClientOrigin}/iam/sign-in-binding?result=invalid", badTicket.Headers.Location!.ToString());

        using var tampered = await anonymous.GetAsync(
            $"/api/v1/iam/auth/sso/bind/consent?state=forged&admin_consent=True&tenant={Guid.CreateVersion7()}");
        Assert.Equal(HttpStatusCode.BadRequest, tampered.StatusCode);
    }

    private WebApplicationFactory<Program> HostWithLinks()
    {
        return factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ExternalSignIn:PublicApiOrigin"] = "https://api.example.test",
                ["ExternalSignIn:ClientOrigins:0"] = ClientOrigin
            })));
    }

    private static async Task<string> RequestTicketAsync(WebApplicationFactory<Program> host, Guid workspace, string provider)
    {
        var link = await SendAsync(host, workspace, new RequestSignInBindingCommand(provider));
        Assert.True(link.IsSuccess, link.Message);
        return Ticket(link.Data!);
    }

    private static string Ticket(SignInBindingLinkResponse link)
    {
        return QueryHelpers.ParseQuery(new Uri(link.Link).Query)["ticket"].ToString();
    }

    private static Task<ST.SharedKernel.Dtos.Common.AppResponse<bool>> CompleteAsync(WebApplicationFactory<Program> host,
        Guid workspace, string ticket, string provider, string directory, string? expected)
    {
        return SendAsync(host, workspace, new CompleteSignInBindingCommand(ticket, provider, directory, directory, expected));
    }

    private static async Task<TResponse> SendAsync<TResponse>(WebApplicationFactory<Program> host, Guid workspace,
        IRequest<TResponse> request)
    {
        await using var scope = host.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IWorkspaceTenantOverride>().TenantId = workspace;
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request);
    }

    private HttpClient Client(Guid tenant, string permissions, string? userId = null)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.AuthenticationScheme);
        client.DefaultRequestHeaders.Add("X-Test-UserId", userId ?? Guid.CreateVersion7().ToString());
        client.DefaultRequestHeaders.Add("X-Test-TenantId", tenant.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Permissions", permissions);
        return client;
    }

    /// <summary>Platform authority is checked against a live, MFA-enabled staff account.</summary>
    private async Task<HttpClient> StaffClientAsync(string permissions)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var name = $"binding-operator-{Guid.CreateVersion7():N}";
        var account = AppUser.CreateSystemUser(DateTimeOffset.UnixEpoch, Tenant.PlatformTenantId, name, name + "@example.test", "test-fixture");
        account.IsActive = true;
        account.EmailConfirmed = true;
        account.TwoFactorEnabled = true;
        Assert.True((await users.CreateAsync(account)).Succeeded);

        var client = Client(Tenant.PlatformTenantId, permissions, account.Id);
        client.DefaultRequestHeaders.Add("X-Test-PlatformStaff", "true");
        return client;
    }
}
