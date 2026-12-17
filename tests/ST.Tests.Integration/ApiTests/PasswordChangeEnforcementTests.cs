using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.WebUtilities;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.ApiTests;

[Collection("Starter API")]
public sealed class PasswordChangeEnforcementTests(StarterTemplateWebApplicationFactory factory)
{
    [Fact]
    public async Task A_flagged_account_can_only_change_its_password_until_it_has_done_so()
    {
        // The recovery and invitation policies allow one caller only a few attempts; keep these tests off the shared limits.
        await using var host = WithoutRateLimiting();
        var tenant = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(tenant);
        using var admin = host.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.AuthenticationScheme);
        admin.DefaultRequestHeaders.Add("X-Test-TenantId", tenant.ToString());
        admin.DefaultRequestHeaders.Add("X-Test-Permissions", "users.create,users.edit,users.deactivate");
        using var anonymous = host.CreateClient(new() { HandleCookies = false });
        anonymous.DefaultRequestHeaders.Add("X-Tenant-Id", tenant.ToString());
        using var mail = factory.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
        mail.BaseAddress = factory.MailpitApi;
        var name = $"flagged-{Guid.CreateVersion7():N}";
        var email = name + "@example.test";
        const string invited = "InvitedPassword42!";
        const string chosen = "ChosenPassword84!";

        using var create = await admin.PostAsJsonAsync("/api/v1/iam/admin/users",
            new CreateAppUserRequest(name, email, "InitialPassword42!", "Neutral", "Account", null, []));
        create.EnsureSuccessStatusCode();
        var id = (await create.Content.ReadFromJsonAsync<AppResponse<AppUserResponse>>())!.Data!.Id;
        (await admin.PatchAsync($"/api/v1/iam/admin/users/{id}/activate", null)).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/v1/iam/admin/users/{id}/invite", null)).EnsureSuccessStatusCode();
        var link = new Uri(WebUtility.HtmlDecode(Regex.Match(await ReadEmailAsync(mail, "Your account invitation", email), "href=\"([^\"]+)\"").Groups[1].Value));
        var token = QueryHelpers.ParseQuery(link.Query)["token"].ToString();

        // The invitation link is checked up front, and used up by the acceptance.
        using var before = await anonymous.PostAsJsonAsync("/api/v1/iam/auth/invitation/validate", new InspectAccountInvitationRequest(id, token));
        Assert.True((await before.Content.ReadFromJsonAsync<AppResponse<bool>>())!.IsSuccess);
        using var accepted = await anonymous.PostAsJsonAsync("/api/v1/iam/auth/invitation/accept",
            new AcceptAccountInvitationRequest(id, token, invited, invited));
        accepted.EnsureSuccessStatusCode();
        using var after = await anonymous.PostAsJsonAsync("/api/v1/iam/auth/invitation/validate", new InspectAccountInvitationRequest(id, token));
        Assert.False((await after.Content.ReadFromJsonAsync<AppResponse<bool>>())!.IsSuccess);

        // Granting access again sets the flag: the account must choose a new password before anything else.
        using var rotation = JsonContent.Create(new DeactivateUserRequest("Rotation"));
        using var deactivate = await admin.PatchAsync($"/api/v1/iam/admin/users/{id}/deactivate", rotation);
        deactivate.EnsureSuccessStatusCode();
        (await admin.PatchAsync($"/api/v1/iam/admin/users/{id}/activate", null)).EnsureSuccessStatusCode();
        var login = await LoginAsync(anonymous, name, invited);
        Assert.True(login.IsAuthenticated);
        using var signedIn = host.CreateClient(new() { HandleCookies = false });
        signedIn.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);

        using var blocked = await signedIn.GetAsync("/api/v1/iam/auth/passkeys");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Contains("PASSWORD_CHANGE_REQUIRED", await blocked.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using var me = await signedIn.GetAsync("/api/v1/iam/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.True((await me.Content.ReadFromJsonAsync<AppResponse<CurrentUserResponse>>())!.Data!.PasswordChangeRequired);

        using var wrong = await signedIn.PostAsJsonAsync("/api/v1/iam/auth/password/change", new ChangePasswordRequest("Wrong-password-1!", chosen));
        Assert.False((await wrong.Content.ReadFromJsonAsync<AppResponse<bool>>())!.IsSuccess);
        using(var stillBlocked = await signedIn.GetAsync("/api/v1/iam/auth/passkeys"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, stillBlocked.StatusCode);
        }

        using var changed = await signedIn.PostAsJsonAsync("/api/v1/iam/auth/password/change", new ChangePasswordRequest(invited, chosen));
        changed.EnsureSuccessStatusCode();
        Assert.True((await changed.Content.ReadFromJsonAsync<AppResponse<bool>>())!.IsSuccess);

        // The flag is cleared: the same token is no longer held at the gate, and a new sign-in carries no requirement.
        using var open = await signedIn.GetAsync("/api/v1/iam/auth/passkeys");
        Assert.NotEqual(HttpStatusCode.Forbidden, open.StatusCode);
        var again = await LoginAsync(anonymous, name, chosen);
        using var fresh = host.CreateClient(new() { HandleCookies = false });
        fresh.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", again.Token);
        using var freshMe = await fresh.GetAsync("/api/v1/iam/auth/me");
        Assert.False((await freshMe.Content.ReadFromJsonAsync<AppResponse<CurrentUserResponse>>())!.Data!.PasswordChangeRequired);
        using var freshOpen = await fresh.GetAsync("/api/v1/iam/auth/passkeys");
        Assert.NotEqual(HttpStatusCode.Forbidden, freshOpen.StatusCode);
    }

    [Fact]
    public async Task A_password_reset_link_is_checked_before_the_form_and_a_revoked_account_is_refused()
    {
        // The recovery and invitation policies allow one caller only a few attempts; keep these tests off the shared limits.
        await using var host = WithoutRateLimiting();
        var tenant = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(tenant);
        using var admin = host.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.AuthenticationScheme);
        admin.DefaultRequestHeaders.Add("X-Test-TenantId", tenant.ToString());
        admin.DefaultRequestHeaders.Add("X-Test-Permissions", "users.create,users.edit,users.deactivate");
        using var anonymous = host.CreateClient(new() { HandleCookies = false });
        anonymous.DefaultRequestHeaders.Add("X-Tenant-Id", tenant.ToString());
        using var mail = factory.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
        mail.BaseAddress = factory.MailpitApi;
        var name = $"recover-{Guid.CreateVersion7():N}";
        var email = name + "@example.test";
        using var create = await admin.PostAsJsonAsync("/api/v1/iam/admin/users",
            new CreateAppUserRequest(name, email, "InitialPassword42!", "Neutral", "Account", null, []));
        create.EnsureSuccessStatusCode();
        var id = (await create.Content.ReadFromJsonAsync<AppResponse<AppUserResponse>>())!.Data!.Id;
        (await admin.PatchAsync($"/api/v1/iam/admin/users/{id}/activate", null)).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/v1/iam/admin/users/{id}/invite", null)).EnsureSuccessStatusCode();
        var invitation = new Uri(WebUtility.HtmlDecode(Regex.Match(await ReadEmailAsync(mail, "Your account invitation", email), "href=\"([^\"]+)\"").Groups[1].Value));
        var invitationToken = QueryHelpers.ParseQuery(invitation.Query)["token"].ToString();
        using var accepted = await anonymous.PostAsJsonAsync("/api/v1/iam/auth/invitation/accept",
            new AcceptAccountInvitationRequest(id, invitationToken, "InvitedPassword42!", "InvitedPassword42!"));
        accepted.EnsureSuccessStatusCode();

        (await anonymous.PostAsJsonAsync("/api/v1/iam/auth/password/forgot", new ForgotPasswordRequest(email))).EnsureSuccessStatusCode();
        var code = Regex.Match(await ReadEmailAsync(mail, "Password reset code", email), @"<strong>(\d{6})</strong>").Groups[1].Value;
        using var verified = await anonymous.PostAsJsonAsync("/api/v1/iam/auth/password/reset/verify-otp", new VerifyPasswordResetOtpRequest(email, code));
        var resetToken = (await verified.Content.ReadFromJsonAsync<AppResponse<PasswordResetOtpVerificationResponse>>())!.Data!.TransitionToken;

        Assert.True(await IsUsableAsync(anonymous, email, resetToken));
        var garbage = await ValidateAsync(anonymous, email, "not-a-token");
        var unknown = await ValidateAsync(anonymous, "nobody@example.test", resetToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, garbage.Status);
        Assert.Equal(garbage, unknown);
        Assert.Contains("no longer valid", garbage.Detail, StringComparison.Ordinal);

        using var left = JsonContent.Create(new DeactivateUserRequest("Left"));
        (await admin.PatchAsync($"/api/v1/iam/admin/users/{id}/deactivate", left)).EnsureSuccessStatusCode();
        Assert.False(await IsUsableAsync(anonymous, email, resetToken));
    }

    private WebApplicationFactory<Program> WithoutRateLimiting()
    {
        return factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:Enabled"] = "false"
            })));
    }

    private static async Task<bool> IsUsableAsync(HttpClient client, string email, string token)
    {
        return (await ValidateAsync(client, email, token)).Status == HttpStatusCode.OK;
    }

    // A refusal is a business-rule problem response; compare the status and the detail text the caller would see.
    private static async Task<(HttpStatusCode Status, string Detail)> ValidateAsync(HttpClient client, string email, string token)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/iam/auth/password/reset/validate", new ValidatePasswordResetLinkRequest(email, token));
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var detail = body.RootElement.TryGetProperty("detail", out var text) ? text.GetString() ?? string.Empty : string.Empty;

        return (response.StatusCode, detail);
    }

    private static async Task<LoginResponse> LoginAsync(HttpClient client, string name, string password)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/iam/auth/login",
            new { UserName = name, Password = password, RememberMe = false, DeviceFingerprint = "certification" });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<AppResponse<LoginResponse>>();
        Assert.True(result!.IsSuccess, result.Message);

        return result.Data!;
    }

    private static async Task<string> ReadEmailAsync(HttpClient client, string subject, string email)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            using var summary = await client.GetFromJsonAsync<JsonDocument>("/api/v1/messages");
            var messages = summary!.RootElement.GetProperty("messages").EnumerateArray().Where(message =>
                message.GetProperty("Subject").GetString() == subject && message.GetProperty("To").EnumerateArray()
                    .Any(recipient => recipient.GetProperty("Address").GetString() == email)).ToList();

            if (messages.Count > 0)
            {
                var id = Assert.Single(messages).GetProperty("ID").GetString();
                using var content = await client.GetFromJsonAsync<JsonDocument>("/api/v1/message/" + id);

                return content!.RootElement.GetProperty("HTML").GetString()!;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100));
        }

        throw new TimeoutException($"No '{subject}' email arrived.");
    }
}
