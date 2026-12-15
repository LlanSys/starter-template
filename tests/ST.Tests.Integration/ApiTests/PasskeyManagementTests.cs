using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Domain.Shared.Contracts.Settings;
using ST.Persistence.Features.IAM.DataContext;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.ApiTests;

/// <summary>
/// A signed-in user can remove their own passkeys, including ones left over from another local address, and the list
/// shows which domain each was registered for.
/// </summary>
[Collection("Starter API")]
public sealed class PasskeyManagementTests(StarterTemplateWebApplicationFactory factory)
{
    private const string Auth = "/api/v1/iam/auth";

    [Fact]
    public async Task OwnerSeesDomainFlagsAndRemovingAPasskeyStopsItSigningIn()
    {
        var tenant = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(tenant);
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<IWorkspaceTenantOverride>().TenantId = tenant;
        var serverDomain = services.GetRequiredService<IOptions<PasskeySettings>>().Value.ServerDomain.ToLowerInvariant();
        var owner = await CreateUserAsync(services, tenant, "passkey-owner");
        var other = await CreateUserAsync(services, tenant, "passkey-other");
        var current = await AddCredentialAsync(services, owner, serverDomain);
        var moved = await AddCredentialAsync(services, owner, "previous." + serverDomain);
        var legacy = await AddCredentialAsync(services, owner, null);
        var foreign = await AddCredentialAsync(services, other, serverDomain);
        using var client = await SignedInClientAsync(services, owner);
        await using var unlimited = WithoutRateLimiting();
        using var anonymous = Anonymous(unlimited, tenant);

        var listed = await ListAsync(client);
        Assert.Equal(3, listed.Count);
        Assert.Equal(serverDomain, listed.Single(item => item.Id == current.Id).Domain);
        Assert.True(listed.Single(item => item.Id == current.Id).IsUsableHere);
        Assert.False(listed.Single(item => item.Id == moved.Id).IsUsableHere);
        Assert.Null(listed.Single(item => item.Id == legacy.Id).Domain);
        Assert.False(listed.Single(item => item.Id == legacy.Id).IsUsableHere);
        Assert.DoesNotContain(listed, item => item.Id == foreign.Id);

        // The credential is found, so sign-in reaches signature verification (which the fake assertion fails).
        Assert.Equal("Passkey validation failed.", await PasskeySignInMessageAsync(anonymous, null, current));
        Assert.Equal("Passkey validation failed.", await PasskeySignInMessageAsync(anonymous, owner.UserName, current));

        using var deniedRemoval = await client.DeleteAsync($"{Auth}/passkeys/{foreign.Id}");
        Assert.False(deniedRemoval.IsSuccessStatusCode);
        Assert.Equal("Passkey not found.", await ProblemDetailAsync(deniedRemoval));

        using var removal = await client.DeleteAsync($"{Auth}/passkeys/{current.Id}");
        Assert.Equal(HttpStatusCode.OK, removal.StatusCode);
        Assert.True((await removal.Content.ReadFromJsonAsync<AppResponse<bool>>())!.IsSuccess);

        using var unauthenticated = await anonymous.DeleteAsync($"{Auth}/passkeys/{moved.Id}");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);

        var iam = services.GetRequiredService<IamDBContext>();
        var credentials = await iam.Fido2Credentials.IgnoreQueryFilters().AsNoTracking()
            .Where(item => item.Id == current.Id || item.Id == foreign.Id || item.Id == moved.Id)
            .ToDictionaryAsync(item => item.Id);

        Assert.True(credentials[current.Id].IsDeleted);
        Assert.Equal(owner.Id, credentials[current.Id].DeletedBy);
        Assert.False(credentials[foreign.Id].IsDeleted);
        Assert.False(credentials[moved.Id].IsDeleted);

        Assert.DoesNotContain(await ListAsync(client), item => item.Id == current.Id);
        Assert.Equal("Invalid login attempt.", await PasskeySignInMessageAsync(anonymous, null, current));
        Assert.Equal("Invalid login attempt.", await PasskeySignInMessageAsync(anonymous, owner.UserName, current));
    }

    [Fact]
    public async Task TypedUserNameOrEmailFindsThePasskeyOwnerAndAUserNameWinsOverAnotherAccountsEmail()
    {
        var tenant = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(tenant);
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<IWorkspaceTenantOverride>().TenantId = tenant;
        var emailed = await CreateUserAsync(services, tenant, "passkey-emailed");
        var named = await CreateUserAsync(services, tenant, "passkey-named");
        var emailedPasskey = await AddCredentialAsync(services, emailed, null);
        var namedPasskey = await AddCredentialAsync(services, named, null);
        await using var unlimited = WithoutRateLimiting();
        using var anonymous = Anonymous(unlimited, tenant);

        // Finding the owner's passkey takes sign-in as far as signature verification (which the fake assertion fails).
        foreach (var typed in new[] { emailed.UserName!, emailed.UserName!.ToUpperInvariant(), emailed.Email!, $" {emailed.Email!.ToUpperInvariant()} " })
        {
            Assert.Equal("Passkey validation failed.", await PasskeySignInMessageAsync(anonymous, typed, emailedPasskey));
        }

        using var unknown = await anonymous.PostAsJsonAsync($"{Auth}/passkey/login/options",
            new RequestPasskeyLoginOptionsRequest($"nobody-{Guid.CreateVersion7():N}@example.test"));

        Assert.False(unknown.IsSuccessStatusCode);
        Assert.Equal("Invalid login attempt.", await ProblemDetailAsync(unknown));

        // Another account takes that email as its user name: the typed text now means the account named so.
        var users = services.GetRequiredService<UserManager<AppUser>>();
        Assert.True((await users.SetUserNameAsync(named, emailed.Email)).Succeeded);

        Assert.Equal("Passkey validation failed.", await PasskeySignInMessageAsync(anonymous, emailed.Email, namedPasskey));
        Assert.Equal("Invalid login attempt.", await PasskeySignInMessageAsync(anonymous, emailed.Email, emailedPasskey));
    }

    // Passkey sign-in shares the LoginPolicy budget. Use a host without rate limiting so these attempts don't
    // queue other tests' sign-ins in the shared host past their client timeout.
    private WebApplicationFactory<Program> WithoutRateLimiting()
    {
        return factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:Enabled"] = "false"
            })));
    }

    private static HttpClient Anonymous(WebApplicationFactory<Program> host, Guid tenant)
    {
        var client = host.CreateClient(new()
        {
            HandleCookies = false
        });

        client.DefaultRequestHeaders.Add("X-Tenant-Id", tenant.ToString());
        return client;
    }

    private static async Task<AppUser> CreateUserAsync(IServiceProvider services, Guid tenant, string prefix)
    {
        var name = $"{prefix}-{Guid.CreateVersion7():N}";
        var user = AppUser.CreateSystemUser(DateTimeOffset.UnixEpoch, tenant, name, name + "@example.test", "test");
        user.IsActive = true;
        user.EmailConfirmed = true;
        Assert.True((await services.GetRequiredService<UserManager<AppUser>>().CreateAsync(user)).Succeeded);
        return user;
    }

    private static async Task<Fido2Credential> AddCredentialAsync(IServiceProvider services, AppUser user, string? domain)
    {
        var credential = new Fido2Credential
        {
            UserId = user.Id,
            TenantId = user.TenantId,
            CredentialId = Guid.CreateVersion7().ToByteArray(),
            UserHandle = Encoding.UTF8.GetBytes(user.Id),
            PublicKey = [1, 2, 3],
            CredType = "public-key",
            RegDate = DateTimeOffset.UtcNow,
            RelyingPartyDomain = domain,
            CreatedBy = user.Id
        };

        var iam = services.GetRequiredService<IamDBContext>();
        iam.Fido2Credentials.Add(credential);
        await iam.SaveChangesAsync();
        return credential;
    }

    private async Task<HttpClient> SignedInClientAsync(IServiceProvider services, AppUser user)
    {
        var session = await services.GetRequiredService<ISessionService>()
            .CreateSessionAsync(user.Id, Guid.CreateVersion7(), "127.0.0.1", "integration");

        Assert.True(session.IsSuccess);
        var claims = await services.GetRequiredService<IClaimsService>().GetUserClaimsAsync(user, session.Data);
        var token = await services.GetRequiredService<IJwtService>().CreateTokenAsync(claims);
        var client = factory.CreateClient(new()
        {
            HandleCookies = false
        });

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<IReadOnlyList<PasskeyResponse>> ListAsync(HttpClient client)
    {
        using var response = await client.GetAsync($"{Auth}/passkeys");
        var body = await response.Content.ReadFromJsonAsync<AppResponse<IReadOnlyList<PasskeyResponse>>>();
        Assert.True(body!.IsSuccess, body.Message);
        return body.Data!;
    }

    private static async Task<string?> PasskeySignInMessageAsync(HttpClient anonymous, string? username, Fido2Credential credential)
    {
        using var optionsResponse = await anonymous.PostAsJsonAsync($"{Auth}/passkey/login/options",
            new RequestPasskeyLoginOptionsRequest(username));

        var options = await optionsResponse.Content.ReadFromJsonAsync<AppResponse<PasskeyLoginOptionsResponse>>();
        Assert.True(options!.IsSuccess, options.Message);
        var id = WebEncoders.Base64UrlEncode(credential.CredentialId);
        var assertion = JsonSerializer.SerializeToElement(new
        {
            id,
            rawId = id,
            type = "public-key",
            response = new
            {
                authenticatorData = "AA",
                clientDataJSON = "AA",
                signature = "AA",
                userHandle = "AA"
            }
        });

        using var login = await anonymous.PostAsJsonAsync($"{Auth}/passkey/login",
            new LoginWithPasskeyRequest(username, options.Data!.CorrelationId, assertion));

        Assert.False(login.IsSuccessStatusCode);
        return await ProblemDetailAsync(login);
    }

    private static async Task<string?> ProblemDetailAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return problem.RootElement.TryGetProperty("detail", out var detail) ? detail.GetString() : null;
    }
}
