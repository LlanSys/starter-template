using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using ST.Application.Features.ControlPlane.Tenants.Commands;
using ST.Application.Features.ControlPlane.Tenants.Contracts;
using ST.Application.Features.IAM.Users.Contracts.Interfaces;
using ST.Domain.Features.ControlPlane.Modules.Entities;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Domain.Shared.Contracts.Common;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Features.ControlPlane.Provisioning;
using ST.Infrastructure.Features.ControlPlane.Tenants.CommandHandlers;
using ST.Persistence.Features.ControlPlane.DataContext;
using ST.Persistence.Features.IAM.DataContext;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane;
using ST.SharedKernel.Features.ControlPlane.Modules;
using ST.SharedKernel.Features.ControlPlane.Modules.Dtos;
using ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;
using ST.SharedKernel.Features.IAM.Permissions.Dtos;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using ST.Tests.Integration.TestFixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ST.Tests.Integration.ControlPlane;

[Collection("Starter API")]
/// <summary>
/// A module enabled after workspace setup can be used and delegated by the workspace administrator at once.
/// StarterTemplate deploys one non-essential module with permissions (Payments); products add their own.
/// </summary>
public sealed partial class ModuleRolloutTests(StarterTemplateWebApplicationFactory factory)
{
    // Module definition keys as seeded; catalogue entries use the lower-case form.
    private const string Payments = "payments";
    private const string Showcase = "showcase";
    private const string ViewPayments = "payments.view";
    private const string AdministratorRole = "Tenant Administrator";
    private const string CopiedRole = "Copied Administrator";
    private const string PaymentsProbe = "/api/v1/shared/payments/capabilities";

    [Fact]
    public async Task AdministratorUsesAndDelegatesAModuleEnabledAfterSetup()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        var other = await WorkspaceAsync(vendor);
        await CopyAdministratorRoleAsync(workspace);

        var before = await PermissionsAsync(workspace, AdministratorRole);
        var copiedBefore = await PermissionsAsync(workspace, CopiedRole);
        var otherBefore = await PermissionsAsync(other, AdministratorRole);
        Assert.DoesNotContain(before, key => key.StartsWith("payments.", StringComparison.OrdinalIgnoreCase));

        var (administrator, _) = await AccountAsync(workspace, AdministratorRole);
        var (otherAdministrator, _) = await AccountAsync(other, AdministratorRole);
        var (colleague, colleagueId) = await AccountAsync(workspace, role: null);
        using var administratorClient = administrator;
        using var otherClient = otherAdministrator;
        using var colleagueClient = colleague;
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(administrator));

        await EnableAsync(vendor, workspace, Payments);

        // The current session uses the module at once, and only this workspace's setup-owned role changed.
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(administrator));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(otherAdministrator));
        var after = await PermissionsAsync(workspace, AdministratorRole);
        var expected = before.Concat(await CatalogueAsync(Payments)).Order(StringComparer.Ordinal);
        Assert.Equal(expected, after);
        Assert.Equal(copiedBefore, await PermissionsAsync(workspace, CopiedRole));
        Assert.Equal(otherBefore, await PermissionsAsync(other, AdministratorRole));

        // Delegation by custom role and by role template.
        var reader = await SendAsync<AdminRoleListResponse>(administrator, HttpMethod.Post, "/api/v1/iam/admin/roles",
            new CreateRoleRequest("Payments Reader"));
        await SendAsync<RolePermissionsResponse>(administrator, HttpMethod.Put, $"/api/v1/iam/admin/roles/{reader.Id}/permissions",
            new UpdateRolePermissionsRequest([ViewPayments]));
        var catalogue = await administrator.GetFromJsonAsync<AppResponse<IReadOnlyList<CatalogueEntryResponse>>>("/api/v1/modules/available");
        var template = catalogue!.Data!.Single(entry => entry.Key == "payments-viewer");
        await SendAsync<AdminRoleListResponse>(administrator, HttpMethod.Post, "/api/v1/iam/admin/roles/apply-template",
            new ApplyRoleTemplateRequest(template.Key, "Payments Viewer", template.Version));

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(colleague));
        await SendAsync<UserRolesResponse>(administrator, HttpMethod.Put, $"/api/v1/iam/admin/users/{colleagueId}/roles",
            new UpdateUserRolesRequest(["Payments Reader", "Payments Viewer"]));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(colleague));

        // The administrator role itself stays assignable because it holds only available permissions.
        await SendAsync<UserRolesResponse>(administrator, HttpMethod.Put, $"/api/v1/iam/admin/users/{colleagueId}/roles",
            new UpdateUserRolesRequest(["Payments Reader", "Payments Viewer", AdministratorRole]));
    }

    [Fact]
    public async Task ReenablingAModuleIsIdempotentAndRestoresMissingPermissions()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        await EnableAsync(vendor, workspace, Payments);
        var granted = await PermissionsAsync(workspace, AdministratorRole);

        await DisableAsync(vendor, workspace, Payments);
        await EnableAsync(vendor, workspace, Payments);
        Assert.Equal(granted, await PermissionsAsync(workspace, AdministratorRole));

        await DisableAsync(vendor, workspace, Payments);
        await RemovePermissionAsync(workspace, ViewPayments);

        // Enabling another module must not restore a permission of the module that is now off.
        await EnableAsync(vendor, workspace, Showcase);
        Assert.DoesNotContain(ViewPayments, await PermissionsAsync(workspace, AdministratorRole));

        await EnableAsync(vendor, workspace, Payments);
        Assert.Equal(granted, await PermissionsAsync(workspace, AdministratorRole));
    }

    [Fact]
    public async Task EveryDeployedModuleCanBeEnabledAndUnknownOnesAreRefused()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        string[] required = ["core", "iam"];
        string[] retired;

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            retired = await scope.ServiceProvider.GetRequiredService<ControlPlaneDBContext>().Set<ModuleDefinition>()
                .Where(module => module.IsRetired || !module.IsActive).Select(module => module.Key).ToArrayAsync();
        }

        // Other tests in this collection may retire a template module; every other deployed module must stay assignable.
        var modules = DeployedModuleManifest.Modules.Except(required, StringComparer.OrdinalIgnoreCase)
            .Except(retired, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.NotEmpty(modules);

        foreach (var module in modules)
        {
            await EnableAsync(vendor, workspace, module);
        }

        using var unknown = await vendor.PostAsJsonAsync(ModulesPath(workspace), new AddTenantModuleRequest { ModuleKey = "not-deployed" });
        Assert.False((await unknown.Content.ReadFromJsonAsync<AppResponse<TenantResponse>>())!.IsSuccess);
    }

    [Fact]
    public async Task AModuleWaitsForItsDependenciesAndAnExpiredOneCanBeRenewed()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        await SetDependenciesAsync(Payments, ["core", Showcase]);

        try
        {
            using var refused = await vendor.PostAsJsonAsync(ModulesPath(workspace), new AddTenantModuleRequest { ModuleKey = Payments });
            Assert.False((await refused.Content.ReadFromJsonAsync<AppResponse<TenantResponse>>())!.IsSuccess);

            await EnableAsync(vendor, workspace, Showcase);
            await EnableAsync(vendor, workspace, Payments);
        }
        finally
        {
            await SetDependenciesAsync(Payments, ["core"]);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ControlPlaneDBContext>();
            var module = await context.TenantModules.SingleAsync(item => item.TenantId == workspace && item.ModuleKey == Payments);
            module.ExpiresAt = DateTimeOffset.UnixEpoch;
            await context.SaveChangesAsync();
        }

        await EnableAsync(vendor, workspace, Payments);
    }

    [Fact]
    public async Task ReconciliationFinishesAGrantOnlyOnTheStampThatOwnsTheWorkspace()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        var before = await PermissionsAsync(workspace, AdministratorRole);

        // The IAM grant fails after ControlPlane committed: the module is on and the request still succeeds.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var handler = ActivatorUtilities.CreateInstance<AddTenantModuleCommandHandler>(scope.ServiceProvider, new FailingAccess());
            var response = await handler.Handle(new AddTenantModuleCommand(workspace,
                new AddTenantModuleRequest { ModuleKey = Payments }), CancellationToken.None);
            Assert.True(response.IsSuccess, response.Message);
            Assert.Contains(Payments, response.Data!.EnabledModules);
        }

        Assert.Equal(before, await PermissionsAsync(workspace, AdministratorRole));

        await ReconcileAsync(Guid.CreateVersion7());
        Assert.Equal(before, await PermissionsAsync(workspace, AdministratorRole));

        var expected = before.Concat(await CatalogueAsync(Payments)).Order(StringComparer.Ordinal).ToArray();
        await ReconcileAsync(Tenant.PlatformTenantId);
        Assert.Equal(expected, await PermissionsAsync(workspace, AdministratorRole));
        await ReconcileAsync(Tenant.PlatformTenantId);
        Assert.Equal(expected, await PermissionsAsync(workspace, AdministratorRole));
    }

    [Fact]
    public async Task ConcurrentGrantsNeverDuplicatePermissions()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        var before = await PermissionsAsync(workspace, AdministratorRole);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ControlPlaneDBContext>();
            context.TenantModules.Add(new TenantModule { TenantId = workspace, ModuleKey = Payments, CreatedBy = "test" });
            await context.SaveChangesAsync();
        }

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ReconcileAsync(Tenant.PlatformTenantId)));
        var expected = before.Concat(await CatalogueAsync(Payments)).Order(StringComparer.Ordinal);
        Assert.Equal(expected, await PermissionsAsync(workspace, AdministratorRole));
    }

    private static string ModulesPath(Guid tenantId)
    {
        return $"/api/v1/control-plane/tenants/{tenantId}/modules";
    }

    private static async Task EnableAsync(HttpClient vendor, Guid tenantId, string module)
    {
        await SendAsync<TenantResponse>(vendor, HttpMethod.Post, ModulesPath(tenantId), new AddTenantModuleRequest { ModuleKey = module });
    }

    private static async Task DisableAsync(HttpClient vendor, Guid tenantId, string module)
    {
        await SendAsync<TenantResponse>(vendor, HttpMethod.Delete, $"{ModulesPath(tenantId)}/{module}", null);
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client)
    {
        using var response = await client.GetAsync(PaymentsProbe);
        return response.StatusCode;
    }

    private static async Task<T> SendAsync<T>(HttpClient client, HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {text}");
        var result = await response.Content.ReadFromJsonAsync<AppResponse<T>>();
        Assert.True(result!.IsSuccess, text);
        return result.Data!;
    }

    private async Task<Guid> WorkspaceAsync(HttpClient vendor)
    {
        var id = Guid.CreateVersion7();
        await factory.RegisterTenantAsync(id);
        await SendAsync<WorkspaceSetupResponse>(vendor, HttpMethod.Post, $"/api/v1/control-plane/tenants/{id}/workspace",
            new InitializeWorkspaceRequest($"admin-{id:N}@example.test", "Tenant", "Owner", false));
        return id;
    }

    private async Task<HttpClient> VendorAsync()
    {
        var (client, _) = await AccountAsync(Tenant.PlatformTenantId, role: null, staff: true);
        return client;
    }

    private async Task<(HttpClient Client, string UserId)> AccountAsync(Guid tenantId, string? role, bool staff = false)
    {
        await using var scope = Scope(tenantId);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var name = $"rollout-{Guid.CreateVersion7():N}";
        var user = AppUser.CreateAccount(DateTimeOffset.UnixEpoch, tenantId, name, "Rollout", "User", $"{name}@example.test", null, "test");
        user.IsActive = true;
        user.EmailConfirmed = true;
        user.TwoFactorEnabled = true;
        Assert.True((await users.CreateAsync(user)).Succeeded);

        if (role is not null)
        {
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        }

        if (staff)
        {
            Assert.True((await users.AddClaimsAsync(user, PlatformPermissions.All.Select(key => new Claim("permission", key))
                .Append(new Claim("platform_staff", "true")))).Succeeded);
        }

        var session = await scope.ServiceProvider.GetRequiredService<ISessionService>()
            .CreateSessionAsync(user.Id, Guid.CreateVersion7(), "127.0.0.1", "test");
        Assert.True(session.IsSuccess);
        var claims = await scope.ServiceProvider.GetRequiredService<IClaimsService>().GetUserClaimsAsync(user, session.Data);
        claims.Add(new Claim("amr", "mfa"));
        var token = await scope.ServiceProvider.GetRequiredService<IJwtService>().CreateTokenAsync(claims);
        var client = factory.CreateClient(new()
        {
            HandleCookies = false
        });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (client, user.Id);
    }

    private async Task CopyAdministratorRoleAsync(Guid tenantId)
    {
        await using var scope = Scope(tenantId);
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
        var role = new AppRole
        {
            Id = Guid.CreateVersion7().ToString(),
            TenantId = tenantId,
            Name = CopiedRole,
            ModuleKey = "iam",
            TemplateKey = "iam-administrator"
        };
        Assert.True((await roles.CreateAsync(role)).Succeeded);
        Assert.True((await roles.AddClaimAsync(role, new Claim("permission", "roles.view"))).Succeeded);
    }

    private async Task RemovePermissionAsync(Guid tenantId, string permission)
    {
        await using var scope = Scope(tenantId);
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
        var role = await roles.FindByNameAsync(AdministratorRole);
        Assert.True((await roles.RemoveClaimAsync(role!, new Claim("permission", permission))).Succeeded);
    }

    /// <summary>Every stored permission row, sorted and not deduplicated, so equality also detects duplicates.</summary>
    private async Task<string[]> PermissionsAsync(Guid tenantId, string roleName)
    {
        await using var scope = Scope(tenantId);
        var iam = scope.ServiceProvider.GetRequiredService<IamDBContext>();
        var keys = await (from role in iam.Roles.IgnoreQueryFilters()
                          join claim in iam.RoleClaims on role.Id equals claim.RoleId
                          where role.TenantId == tenantId && role.Name == roleName && claim.ClaimType == "permission"
                          select claim.ClaimValue!).ToArrayAsync();
        Assert.NotEmpty(keys);
        return keys.Order(StringComparer.Ordinal).ToArray();
    }

    private async Task<string[]> CatalogueAsync(string module)
    {
        var catalogueKey = module.ToLowerInvariant();
        await using var scope = factory.Services.CreateAsyncScope();
        var keys = await scope.ServiceProvider.GetRequiredService<ControlPlaneDBContext>().Set<ModuleCatalogueEntry>()
            .Where(entry => entry.ModuleKey == catalogueKey && entry.Kind == ModuleCatalogueKind.Permission && entry.IsActive)
            .Select(entry => entry.Key).ToArrayAsync();
        Assert.NotEmpty(keys);
        return keys;
    }

    private async Task SetDependenciesAsync(string module, string[] dependencies)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ControlPlaneDBContext>();
        var definition = await context.Set<ModuleDefinition>().SingleAsync(item => item.Key == module);
        definition.DependencyKeys = dependencies;
        await context.SaveChangesAsync();
    }

    private async Task ReconcileAsync(Guid hostStampId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var access = ActivatorUtilities.CreateInstance<WorkspaceAdministratorAccess>(scope.ServiceProvider,
            Options.Create(new OrgSettings { DeploymentStampId = hostStampId }));
        await access.ReconcileAsync(CancellationToken.None);
    }

    private AsyncServiceScope Scope(Guid tenantId)
    {
        var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IWorkspaceTenantOverride>().TenantId = tenantId;
        return scope;
    }

    private sealed class FailingAccess : IWorkspaceAdministratorAccess
    {
        public Task GrantAvailableAsync(Guid tenantId, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Simulated IAM failure.");
        }

        public Task<ModuleAccessPreviewResponse> PreviewAsync(Guid tenantId, string moduleKey, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Simulated IAM failure.");
        }

        public Task ReconcileAsync(CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Simulated IAM failure.");
        }
    }
}
