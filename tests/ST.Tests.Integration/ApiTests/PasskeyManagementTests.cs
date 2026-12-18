using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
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
    private const string Refused = "Invalid login attempt.";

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
        using var passkey = new SoftwarePasskey();
        var current = await AddCredentialAsync(services, owner, serverDomain, passkey);
        var moved = await AddCredentialAsync(services, owner, "previous." + serverDomain);
        var legacy = await AddCredentialAsync(services, owner, null);
        var foreign = await AddCredentialAsync(services, other, serverDomain);
        await using var unlimited = WithoutRateLimiting();
        using var anonymous = Anonymous(unlimited, tenant);

        Assert.Equal(owner.Id, await SignInAsync(unlimited, anonymous, null, owner, passkey, 1));
        Assert.Equal(owner.Id, await SignInAsync(unlimited, anonymous, owner.UserName, owner, passkey, 2));

        // After the passkey sign-ins, because signing in ends the account's sessions on other devices.
        using var client = await SignedInClientAsync(services, owner);

        var listed = await ListAsync(client);
        Assert.Equal(3, listed.Count);
        Assert.Equal(serverDomain, listed.Single(item => item.Id == current.Id).Domain);
        Assert.True(listed.Single(item => item.Id == current.Id).IsUsableHere);
        Assert.False(listed.Single(item => item.Id == moved.Id).IsUsableHere);
        Assert.Null(listed.Single(item => item.Id == legacy.Id).Domain);
        Assert.False(listed.Single(item => item.Id == legacy.Id).IsUsableHere);
        Assert.DoesNotContain(listed, item => item.Id == foreign.Id);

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
        Assert.Equal(Refused, await SignInAsync(unlimited, anonymous, null, owner, passkey, 3));
        Assert.Equal(Refused, await SignInAsync(unlimited, anonymous, owner.UserName, owner, passkey, 4));
    }

    [Fact]
    public async Task AUserRegistersAPasskeyThroughTheApiAndSignsInWithIt()
    {
        var tenant = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(tenant);
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<IWorkspaceTenantOverride>().TenantId = tenant;
        var settings = services.GetRequiredService<IOptions<PasskeySettings>>().Value;
        var owner = await CreateUserAsync(services, tenant, "passkey-register");
        using var client = await SignedInClientAsync(services, owner);
        using var touchOnly = new SoftwarePasskey { VerifiesUser = false };
        using var passkey = new SoftwarePasskey();

        // A key that only proves presence is refused: the registration options require user verification.
        var refusedOptions = await RegistrationOptionsAsync(client);
        using var refused = await client.PostAsJsonAsync(
            $"{Auth}/passkey/register",
            new RegisterPasskeyRequest(touchOnly.Register(refusedOptions, settings.Origins.First())));

        Assert.False(refused.IsSuccessStatusCode);
        Assert.Empty(await ListAsync(client));

        var options = await RegistrationOptionsAsync(client);
        using var registered = await client.PostAsJsonAsync(
            $"{Auth}/passkey/register",
            new RegisterPasskeyRequest(passkey.Register(options, settings.Origins.First())));

        Assert.Equal(HttpStatusCode.OK, registered.StatusCode);
        Assert.True((await registered.Content.ReadFromJsonAsync<AppResponse<bool>>())!.IsSuccess);
        var listed = Assert.Single(await ListAsync(client));
        Assert.Equal(settings.ServerDomain, listed.Domain, StringComparer.OrdinalIgnoreCase);
        Assert.True(listed.IsUsableHere);

        await using var unlimited = WithoutRateLimiting();
        using var anonymous = Anonymous(unlimited, tenant);
        Assert.Equal(owner.Id, await SignInAsync(unlimited, anonymous, null, owner, passkey, 1));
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
        using var emailedPasskey = new SoftwarePasskey();
        using var namedPasskey = new SoftwarePasskey();
        await AddCredentialAsync(services, emailed, null, emailedPasskey);
        await AddCredentialAsync(services, named, null, namedPasskey);
        await using var unlimited = WithoutRateLimiting();
        using var anonymous = Anonymous(unlimited, tenant);

        uint counter = 0;

        foreach (var typed in new[] { emailed.UserName!, emailed.UserName!.ToUpperInvariant(), emailed.Email!, $" {emailed.Email!.ToUpperInvariant()} " })
        {
            Assert.Equal(emailed.Id, await SignInAsync(unlimited, anonymous, typed, emailed, emailedPasskey, ++counter));
        }

        // Another account takes that email as its user name: the typed text now means the account named so.
        var users = services.GetRequiredService<UserManager<AppUser>>();
        Assert.True((await users.SetUserNameAsync(named, emailed.Email)).Succeeded);

        Assert.Equal(named.Id, await SignInAsync(unlimited, anonymous, emailed.Email, named, namedPasskey, 1));
        Assert.Equal(Refused, await SignInAsync(unlimited, anonymous, emailed.Email, emailed, emailedPasskey, ++counter));
    }

    [Fact]
    public async Task AnAnonymousCallerCannotTellWhichAccountsExist()
    {
        var tenant = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(tenant);
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<IWorkspaceTenantOverride>().TenantId = tenant;
        var withPasskey = await CreateUserAsync(services, tenant, "passkey-real");
        var withoutPasskey = await CreateUserAsync(services, tenant, "passkey-none");
        var inactive = await CreateUserAsync(services, tenant, "passkey-inactive", user => user.IsActive = false);
        var unconfirmed = await CreateUserAsync(services, tenant, "passkey-unconfirmed", user => user.EmailConfirmed = false);
        using var passkey = new SoftwarePasskey();
        using var inactivePasskey = new SoftwarePasskey();
        using var unconfirmedPasskey = new SoftwarePasskey();
        using var unregistered = new SoftwarePasskey();
        await AddCredentialAsync(services, withPasskey, null, passkey);
        await AddCredentialAsync(services, inactive, null, inactivePasskey);
        await AddCredentialAsync(services, unconfirmed, null, unconfirmedPasskey);
        await using var unlimited = WithoutRateLimiting();
        using var anonymous = Anonymous(unlimited, tenant);
        var unknown = $"nobody-{Guid.CreateVersion7():N}@example.test";

        // Earlier clients send the typed name with the request for options; it must make no difference.
        var expected = await OptionsShapeAsync(anonymous, unknown);

        foreach (var typed in new[] { withPasskey.UserName, withPasskey.Email, withoutPasskey.Email, inactive.Email, unconfirmed.Email, null })
        {
            Assert.Equal(expected, await OptionsShapeAsync(anonymous, typed));
        }

        // Guessing with a passkey the server has never seen gives one answer, whoever's name is typed.
        foreach (var typed in new[] { unknown, withPasskey.UserName, withPasskey.Email, withoutPasskey.Email, inactive.Email, unconfirmed.Email, null })
        {
            Assert.Equal(Refused, await SignInAsync(unlimited, anonymous, typed, withPasskey, unregistered, 1));
        }

        // So does a registered passkey that may not sign in: wrong account, inactive, unconfirmed or a bad signature.
        Assert.Equal(Refused, await SignInAsync(unlimited, anonymous, unknown, withPasskey, passkey, 1));
        Assert.Equal(Refused, await SignInAsync(unlimited, anonymous, withoutPasskey.Email, withPasskey, passkey, 1));
        Assert.Equal(Refused, await SignInAsync(unlimited, anonymous, withPasskey.Email, withoutPasskey, passkey, 1));

        foreach (var typed in new[] { null, inactive.Email })
        {
            Assert.Equal(Refused, await SignInAsync(unlimited, anonymous, typed, inactive, inactivePasskey, 1));
        }

        foreach (var typed in new[] { null, unconfirmed.Email })
        {
            Assert.Equal(Refused, await SignInAsync(unlimited, anonymous, typed, unconfirmed, unconfirmedPasskey, 1));
        }

        Assert.Equal(withPasskey.Id, await SignInAsync(unlimited, anonymous, withPasskey.Email, withPasskey, passkey, 1));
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

    private static async Task<AppUser> CreateUserAsync(IServiceProvider services, Guid tenant, string prefix,
        Action<AppUser>? change = null)
    {
        var name = $"{prefix}-{Guid.CreateVersion7():N}";
        var user = AppUser.CreateSystemUser(DateTimeOffset.UnixEpoch, tenant, name, name + "@example.test", "test");
        user.IsActive = true;
        user.EmailConfirmed = true;
        change?.Invoke(user);
        Assert.True((await services.GetRequiredService<UserManager<AppUser>>().CreateAsync(user)).Succeeded);
        return user;
    }

    private static async Task<Fido2Credential> AddCredentialAsync(IServiceProvider services, AppUser user, string? domain,
        SoftwarePasskey? passkey = null)
    {
        var credential = new Fido2Credential
        {
            UserId = user.Id,
            TenantId = user.TenantId,
            CredentialId = passkey?.CredentialId ?? Guid.CreateVersion7().ToByteArray(),
            UserHandle = Encoding.UTF8.GetBytes(user.Id),
            PublicKey = passkey?.PublicKey ?? [1, 2, 3],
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

    private static async Task<JsonElement> RegistrationOptionsAsync(HttpClient client)
    {
        using var response = await client.PostAsync($"{Auth}/passkey/register/options", null);
        var body = await response.Content.ReadFromJsonAsync<AppResponse<JsonElement>>();
        Assert.True(body!.IsSuccess, body.Message);
        return body.Data;
    }

    private static async Task<IReadOnlyList<PasskeyResponse>> ListAsync(HttpClient client)
    {
        using var response = await client.GetAsync($"{Auth}/passkeys");
        var body = await response.Content.ReadFromJsonAsync<AppResponse<IReadOnlyList<PasskeyResponse>>>();
        Assert.True(body!.IsSuccess, body.Message);
        return body.Data!;
    }

    /// <summary>The whole answer to a request for options, with only the random and time-ordered values blanked.</summary>
    private static async Task<string> OptionsShapeAsync(HttpClient anonymous, string? typed)
    {
        using var response = await anonymous.PostAsJsonAsync($"{Auth}/passkey/login/options", new
        {
            username = typed
        });

        var text = await response.Content.ReadAsStringAsync();
        var body = JsonSerializer.Deserialize<AppResponse<PasskeyLoginOptionsResponse>>(text, JsonSerializerOptions.Web);
        Assert.True(body!.IsSuccess, body.Message);
        Assert.Empty(body.Data!.Options.GetProperty("allowCredentials").EnumerateArray());
        var headers = string.Join(",", response.Headers.Concat(response.Content.Headers).Select(header => header.Key)
            .Order(StringComparer.OrdinalIgnoreCase));

        var shape = text
            .Replace(body.Data.CorrelationId.ToString(), "correlation", StringComparison.OrdinalIgnoreCase)
            .Replace(body.Data.Options.GetProperty("challenge").GetString()!, "challenge", StringComparison.Ordinal);

        return $"{(int)response.StatusCode} {headers} {shape}";
    }

    /// <summary>Signs in with the passkey; returns the signed-in account's id, or the message when refused.</summary>
    private static async Task<string?> SignInAsync(WebApplicationFactory<Program> host, HttpClient anonymous, string? typed,
        AppUser handle, SoftwarePasskey passkey, uint counter)
    {
        using var optionsResponse = await anonymous.PostAsync($"{Auth}/passkey/login/options", null);
        var options = await optionsResponse.Content.ReadFromJsonAsync<AppResponse<PasskeyLoginOptionsResponse>>();
        Assert.True(options!.IsSuccess, options.Message);
        var origin = host.Services.GetRequiredService<IOptions<PasskeySettings>>().Value.Origins.First();
        var assertion = passkey.Sign(options.Data!.Options, origin, handle.Id, counter);

        using var login = await anonymous.PostAsJsonAsync($"{Auth}/passkey/login",
            new LoginWithPasskeyRequest(typed, options.Data.CorrelationId, assertion));

        if (!login.IsSuccessStatusCode)
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, login.StatusCode);
            return await ProblemDetailAsync(login);
        }

        var signedIn = await login.Content.ReadFromJsonAsync<AppResponse<LoginResponse>>();
        Assert.True(signedIn!.IsSuccess, signedIn.Message);
        return signedIn.Data!.UserId;
    }

    private static async Task<string?> ProblemDetailAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return problem.RootElement.TryGetProperty("detail", out var detail) ? detail.GetString() : null;
    }
}
