using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using ST.Tests.Integration.TestFixtures;

namespace ST.Tests.Integration.ApiTests;

/// <summary>
/// The sign-in form asks for "Username or email": both sign in the same account through the real API and database,
/// and a wrong password typed with the email counts against that account.
/// </summary>
[Collection("Starter API")]
public sealed class PasswordSignInTests(StarterTemplateWebApplicationFactory factory)
{
    private const string Password = "InitialPassword42!";

    [Fact]
    public async Task UserNameOrEmailInAnyCaseSignsInTheSameAccount()
    {
        var (tenant, id, name, email) = await CreateAccountAsync();
        using var anonymous = Anonymous(tenant);

        foreach (var typed in new[] { name, email, email.ToUpperInvariant() })
        {
            var result = await SignInAsync(anonymous, typed, Password);
            Assert.True(result.IsSuccess, $"{typed}: {result.Message}");
            Assert.Equal(id, result.Data!.UserId);
        }
    }

    [Fact]
    public async Task UnknownAccountAndWrongPasswordByEmailGetTheSameAnswerAndTheFailureCounts()
    {
        var (tenant, id, _, email) = await CreateAccountAsync();
        using var anonymous = Anonymous(tenant);

        var unknown = await SignInAsync(anonymous, $"nobody-{Guid.CreateVersion7():N}@example.test", Password);
        var wrong = await SignInAsync(anonymous, email.ToUpperInvariant(), "NotThePassword42!");

        Assert.False(unknown.IsSuccess);
        Assert.False(wrong.IsSuccess);
        Assert.Equal(unknown.Message, wrong.Message);

        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IWorkspaceTenantOverride>().TenantId = tenant;
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var account = await users.FindByIdAsync(id);
        Assert.Equal(1, await users.GetAccessFailedCountAsync(account!));
    }

    private async Task<(Guid Tenant, string Id, string Name, string Email)> CreateAccountAsync()
    {
        var tenant = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(tenant);
        using var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.AuthenticationScheme);
        admin.DefaultRequestHeaders.Add("X-Test-TenantId", tenant.ToString());
        admin.DefaultRequestHeaders.Add("X-Test-Permissions", "users.create,users.edit");
        var name = $"signin-{Guid.CreateVersion7():N}";
        var email = name + "@example.test";

        using var create = await admin.PostAsJsonAsync("/api/v1/iam/admin/users",
            new CreateAppUserRequest(name, email, Password, "Neutral", "Account", null, []));

        create.EnsureSuccessStatusCode();
        var id = (await create.Content.ReadFromJsonAsync<AppResponse<AppUserResponse>>())!.Data!.Id;
        using var activate = await admin.PatchAsync($"/api/v1/iam/admin/users/{id}/activate", null);
        activate.EnsureSuccessStatusCode();

        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IWorkspaceTenantOverride>().TenantId = tenant;
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var account = await users.FindByIdAsync(id);
        account!.EmailConfirmed = true;
        Assert.True((await users.UpdateAsync(account)).Succeeded);
        return (tenant, id, name, email);
    }

    private HttpClient Anonymous(Guid tenant)
    {
        var client = factory.CreateClient(new()
        {
            HandleCookies = false
        });

        client.DefaultRequestHeaders.Add("X-Tenant-Id", tenant.ToString());
        return client;
    }

    private static async Task<AppResponse<LoginResponse>> SignInAsync(HttpClient client, string typed, string password)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/iam/auth/login", new
        {
            UserName = typed,
            Password = password,
            RememberMe = false,
            DeviceFingerprint = "sign-in-test"
        });

        return (await response.Content.ReadFromJsonAsync<AppResponse<LoginResponse>>())!;
    }
}
