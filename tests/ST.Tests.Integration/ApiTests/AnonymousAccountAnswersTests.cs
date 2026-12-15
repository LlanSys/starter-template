using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.ApiTests;

/// <summary>
/// Someone who is not signed in must get the same answer from every sign-in and recovery endpoint whether or not the
/// account they name exists.
/// </summary>
[Collection("Starter API")]
public sealed class AnonymousAccountAnswersTests(StarterTemplateWebApplicationFactory factory)
{
    private const string Auth = "/api/v1/iam/auth";
    private const string Password = "InitialPassword42!";
    private const string WrongPassword = "NotThePassword42!";

    [Fact]
    public async Task PasswordSignInAnswersEveryRefusalTheSameWay()
    {
        await using var host = WithoutRateLimiting();
        var tenant = await CreateTenantAsync();
        using var anonymous = Anonymous(host, tenant);
        var active = await CreateUserAsync(tenant, "answer-active");
        var inactive = await CreateUserAsync(tenant, "answer-inactive", user => user.IsActive = false);
        var unconfirmed = await CreateUserAsync(tenant, "answer-unconfirmed", user => user.EmailConfirmed = false);
        var locked = await CreateUserAsync(tenant, "answer-locked", user => user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(5));
        var withoutPassword = await CreateUserAsync(tenant, "answer-sso", password: null);

        var unknown = await SignInAsync(anonymous, UnknownEmail(), WrongPassword);

        foreach (var user in new[] { active, inactive, unconfirmed, locked, withoutPassword })
        {
            Assert.Equal(unknown, await SignInAsync(anonymous, user.Email!, WrongPassword));
        }

        // A locked account must not confirm a guessed password.
        Assert.Equal(unknown, await SignInAsync(anonymous, locked.Email!, Password));

        // The right password proves the caller, who then learns why the account cannot sign in.
        Assert.Contains("This account is inactive.", await SignInAsync(anonymous, inactive.Email!, Password), StringComparison.Ordinal);
        Assert.Contains("Please confirm your email", await SignInAsync(anonymous, unconfirmed.Email!, Password), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForgotPasswordAnswersTheSameAndEmailsOnlyARealAccountWhichIsThenUnlocked()
    {
        await using var host = WithoutRateLimiting();
        var tenant = await CreateTenantAsync();
        using var anonymous = Anonymous(host, tenant);
        var user = await CreateUserAsync(tenant, "answer-recovery");
        var inactive = await CreateUserAsync(tenant, "answer-recovery-inactive", account => account.IsActive = false);
        var unknownEmail = UnknownEmail();

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await SignInAsync(anonymous, user.Email!, WrongPassword);
        }

        Assert.Contains("Invalid user name", await SignInAsync(anonymous, user.Email!, Password), StringComparison.Ordinal);

        var unknown = await PostAsync(anonymous, $"{Auth}/password/forgot", new ForgotPasswordRequest(unknownEmail));
        Assert.Equal(unknown, await PostAsync(anonymous, $"{Auth}/password/forgot", new ForgotPasswordRequest(inactive.Email!)));
        Assert.Equal(unknown, await PostAsync(anonymous, $"{Auth}/password/forgot", new ForgotPasswordRequest(user.Email!)));

        using var mail = factory.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
        mail.BaseAddress = factory.MailpitApi;
        var code = await ReadCodeAsync(mail, user.Email!);
        Assert.Empty(await FindMessagesAsync(mail, unknownEmail));
        Assert.Empty(await FindMessagesAsync(mail, inactive.Email!));

        using var verified = await anonymous.PostAsJsonAsync($"{Auth}/password/reset/verify-otp",
            new VerifyPasswordResetOtpRequest(user.Email!, code));

        var token = (await verified.Content.ReadFromJsonAsync<AppResponse<PasswordResetOtpVerificationResponse>>())!.Data!.TransitionToken;
        const string recovered = "RecoveredPassword84!";
        using var reset = await anonymous.PostAsJsonAsync($"{Auth}/password/reset",
            new ResetPasswordRequest(user.Email!, recovered, null, recovered, token));

        Assert.True((await reset.Content.ReadFromJsonAsync<AppResponse<bool>>())!.IsSuccess);
        Assert.Contains("Login successful", await SignInAsync(anonymous, user.Email!, recovered), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("email-otp/send", "Login")]
    [InlineData("email-otp/send", "PasswordReset")]
    [InlineData("email-otp/verify", "Login")]
    [InlineData("email-otp/verify", "PasswordReset")]
    [InlineData("email-otp/verify", "EmailConfirmation")]
    [InlineData("totp/verify", "Login")]
    public async Task CodeEndpointsAnswerTheSameForAnUnknownAccountId(string endpoint, string purpose)
    {
        await using var host = WithoutRateLimiting();
        var tenant = await CreateTenantAsync();
        using var anonymous = Anonymous(host, tenant);
        var active = await CreateUserAsync(tenant, "answer-code");
        var inactive = await CreateUserAsync(tenant, "answer-code-inactive", user => user.IsActive = false);
        var unconfirmed = await CreateUserAsync(tenant, "answer-code-unconfirmed", user => user.EmailConfirmed = false);
        var unknown = await AskAsync(Guid.CreateVersion7().ToString());

        // More than three tries, so a used-up attempt limit does not show either.
        foreach (var user in new[] { active, active, active, active, active, inactive, unconfirmed })
        {
            Assert.Equal(unknown, await AskAsync(user.Id));
        }

        Task<string> AskAsync(string userId)
        {
            var path = endpoint == "totp/verify" ? "/api/v1/iam/users/totp/verify" : $"{Auth}/{endpoint}";
            return PostAsync(anonymous, path, new
            {
                UserId = userId,
                Code = "123456",
                Purpose = purpose,
                DeviceFingerprint = "answers"
            });
        }
    }

    [Fact]
    public async Task AnonymousCallersCannotReadWhetherAnAccountUsesAnAuthenticator()
    {
        var tenant = await CreateTenantAsync();
        using var anonymous = Anonymous(factory, tenant);
        var user = await CreateUserAsync(tenant, "answer-status");

        using var removed = await anonymous.GetAsync($"{Auth}/otp-status/{user.Id}");
        using var signedInOnly = await anonymous.GetAsync($"/api/v1/iam/users/totp/{user.Id}/status");

        Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, signedInOnly.StatusCode);
    }

    // These tests make more attempts than the sign-in policies allow one caller.
    private WebApplicationFactory<Program> WithoutRateLimiting()
    {
        return factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:Enabled"] = "false"
            })));
    }

    private async Task<Guid> CreateTenantAsync()
    {
        var tenant = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(tenant);
        return tenant;
    }

    private async Task<AppUser> CreateUserAsync(Guid tenant, string prefix, Action<AppUser>? change = null, string? password = Password)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IWorkspaceTenantOverride>().TenantId = tenant;
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var name = $"{prefix}-{Guid.CreateVersion7():N}";
        var user = AppUser.CreateSystemUser(DateTimeOffset.UnixEpoch, tenant, name, name + "@example.test", "test");
        user.IsActive = true;
        user.EmailConfirmed = true;
        change?.Invoke(user);
        var created = password is null ? await users.CreateAsync(user) : await users.CreateAsync(user, password);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(error => error.Code)));
        return user;
    }

    private static string UnknownEmail()
    {
        return $"nobody-{Guid.CreateVersion7():N}@example.test";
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

    private static Task<string> SignInAsync(HttpClient anonymous, string typed, string password)
    {
        return PostAsync(anonymous, $"{Auth}/login", new
        {
            UserName = typed,
            Password = password,
            RememberMe = false,
            DeviceFingerprint = "answers"
        });
    }

    /// <summary>The whole answer, without only the values that differ on every request.</summary>
    private static async Task<string> PostAsync(HttpClient anonymous, string path, object body)
    {
        using var response = await anonymous.PostAsJsonAsync(path, body);
        var headers = string.Join(",", response.Headers.Concat(response.Content.Headers).Select(header => header.Key)
            .Order(StringComparer.OrdinalIgnoreCase));

        var text = await response.Content.ReadAsStringAsync();
        var json = text.Length == 0 ? null : JsonNode.Parse(text)!.AsObject();

        foreach (var perRequest in new[] { "traceId", "correlationId", "requestId", "timestamp" })
        {
            json?.Remove(perRequest);
        }

        return $"{(int)response.StatusCode} {headers} {json?.ToJsonString()}";
    }

    private static async Task<string> ReadCodeAsync(HttpClient mail, string email)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var messages = await FindMessagesAsync(mail, email);

            if (messages.Count > 0)
            {
                using var content = await mail.GetFromJsonAsync<JsonDocument>("/api/v1/message/" + Assert.Single(messages));
                return Regex.Match(content!.RootElement.GetProperty("HTML").GetString()!, @"<strong>(\d{6})</strong>").Groups[1].Value;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100));
        }

        throw new TimeoutException("No recovery email arrived.");
    }

    private static async Task<IReadOnlyList<string>> FindMessagesAsync(HttpClient mail, string email)
    {
        using var found = await mail.GetFromJsonAsync<JsonDocument>("/api/v1/search?query=" + Uri.EscapeDataString($"to:\"{email}\""));
        return [.. found!.RootElement.GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("ID").GetString()!)];
    }
}
