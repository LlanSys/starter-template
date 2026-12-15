using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using ST.Application.Features.ControlPlane.Tenants.Contracts;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Infrastructure.Configuration;
using ST.Infrastructure.Features.ControlPlane.Provisioning;
using ST.Persistence.Features.ControlPlane.DataContext;
using ST.Persistence.Features.IAM.DataContext;
using ST.SharedKernel.Dtos.Common;
using ST.SharedKernel.Features.ControlPlane.Modules.Dtos;
using ST.SharedKernel.Features.ControlPlane.Tenants.Dtos;
using ST.SharedKernel.Features.IAM.Permissions.Dtos;
using ST.SharedKernel.Features.IAM.Users.Dtos;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ST.Tests.Integration.ControlPlane;

/// <summary>
/// Role templates whose job spans modules: an IAM template requires "roles.view" and lists "payments.view" as optional,
/// so its roles work without Payments and gain the permission when Payments is enabled.
/// </summary>
public sealed partial class ModuleRolloutTests
{
    private const string ViewRoles = "roles.view";
    private const string FrontDesk = "Front Desk";
    private const string RolesPath = "/api/v1/iam/admin/roles";

    [Fact]
    public async Task ATemplateRoleFollowsItsOptionalModuleWithoutBeingAppliedAgain()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        var template = await TemplateAsync(vendor);
        var (administrator, _) = await AccountAsync(workspace, AdministratorRole);
        var (teller, tellerId) = await AccountAsync(workspace, role: null);
        var (_, secondId) = await AccountAsync(workspace, role: null);
        using var administratorClient = administrator;
        using var tellerClient = teller;

        // Without Payments the role holds only what the template requires, and can be given to people.
        var role = await ApplyAsync(administrator, template);
        Assert.Equal([ViewRoles], await PermissionsAsync(workspace, FrontDesk));
        Assert.Equal([ViewPayments], await PendingAsync(workspace));
        await AssignAsync(administrator, tellerId, FrontDesk);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(teller));

        await EnableAsync(vendor, workspace, Payments);
        Assert.Equal([ViewPayments, ViewRoles], await PermissionsAsync(workspace, FrontDesk));
        Assert.Empty(await PendingAsync(workspace));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(teller));

        // The role keeps the dormant permission while Payments is off. It stays assignable and editable.
        await DisableAsync(vendor, workspace, Payments);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(teller));
        await AssignAsync(administrator, secondId, FrontDesk);
        await AssignAsync(administrator, secondId);
        await SendAsync<RolePermissionsResponse>(administrator, HttpMethod.Put, $"{RolesPath}/{role.Id}/permissions",
            new UpdateRolePermissionsRequest([ViewRoles, ViewPayments]));

        await SendAsync<RolePermissionsResponse>(administrator, HttpMethod.Put, $"{RolesPath}/{role.Id}/permissions",
            new UpdateRolePermissionsRequest([ViewRoles]));

        Assert.Equal([ViewPayments, ViewRoles], await PermissionsAsync(workspace, FrontDesk));

        await EnableAsync(vendor, workspace, Payments);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(teller));
        Assert.Equal([ViewPayments, ViewRoles], await PermissionsAsync(workspace, FrontDesk));
    }

    [Fact]
    public async Task ApplyingATemplateGrantsTheOptionalPermissionsThatAreAvailableNow()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        var template = await TemplateAsync(vendor);
        await EnableAsync(vendor, workspace, Payments);
        var (administrator, _) = await AccountAsync(workspace, AdministratorRole);
        using var administratorClient = administrator;

        var role = await ApplyAsync(administrator, template);
        Assert.Equal([ViewPayments, ViewRoles], await PermissionsAsync(workspace, FrontDesk));
        Assert.Empty(await PendingAsync(workspace));

        // A permission of another module is editable on the role only because its template lists it.
        await SendAsync<RolePermissionsResponse>(administrator, HttpMethod.Put, $"{RolesPath}/{role.Id}/permissions",
            new UpdateRolePermissionsRequest([ViewRoles, ViewPayments, "roles.create"]));

        await RefusedAsync(administrator, HttpMethod.Put, $"{RolesPath}/{role.Id}/permissions",
            new UpdateRolePermissionsRequest([ViewRoles, "payments.create"]));
    }

    [Fact]
    public async Task AnOptionalPermissionAnAdministratorRemovesStaysRemoved()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        var template = await TemplateAsync(vendor);
        var (administrator, _) = await AccountAsync(workspace, AdministratorRole);
        using var administratorClient = administrator;
        var role = await ApplyAsync(administrator, template);
        await EnableAsync(vendor, workspace, Payments);

        await SendAsync<RolePermissionsResponse>(administrator, HttpMethod.Put, $"{RolesPath}/{role.Id}/permissions",
            new UpdateRolePermissionsRequest([ViewRoles]));

        await ReconcileAsync(Tenant.PlatformTenantId);
        Assert.Equal([ViewRoles], await PermissionsAsync(workspace, FrontDesk));
        await DisableAsync(vendor, workspace, Payments);
        await EnableAsync(vendor, workspace, Payments);
        Assert.Equal([ViewRoles], await PermissionsAsync(workspace, FrontDesk));

        // Applying the template again is the administrator's own decision, so it restores the permission.
        await ApplyAsync(administrator, template);
        Assert.Equal([ViewPayments, ViewRoles], await PermissionsAsync(workspace, FrontDesk));
    }

    [Fact]
    public async Task APermissionAddedByHandBeforeTheSweepCanStillBeRemovedForGood()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        var template = await TemplateAsync(vendor);
        var (administrator, _) = await AccountAsync(workspace, AdministratorRole);
        using var administratorClient = administrator;
        var role = await ApplyAsync(administrator, template);
        await AssignModuleWithoutGrantAsync(workspace);
        await AddPermissionAsync(workspace, AdministratorRole, ViewPayments);

        await SendAsync<RolePermissionsResponse>(administrator, HttpMethod.Put, $"{RolesPath}/{role.Id}/permissions",
            new UpdateRolePermissionsRequest([ViewRoles, ViewPayments]));

        Assert.Empty(await PendingAsync(workspace));
        await SendAsync<RolePermissionsResponse>(administrator, HttpMethod.Put, $"{RolesPath}/{role.Id}/permissions",
            new UpdateRolePermissionsRequest([ViewRoles]));

        await ReconcileAsync(Tenant.PlatformTenantId);

        Assert.Equal([ViewRoles], await PermissionsAsync(workspace, FrontDesk));
    }

    [Fact]
    public async Task TheSweepTopsUpTemplateRolesOnceAndOnlyOnTheOwningStamp()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        var template = await TemplateAsync(vendor);
        var (administrator, _) = await AccountAsync(workspace, AdministratorRole);
        using var administratorClient = administrator;
        await ApplyAsync(administrator, template);
        await AssignModuleWithoutGrantAsync(workspace);

        await ReconcileAsync(Guid.CreateVersion7());
        Assert.Equal([ViewRoles], await PermissionsAsync(workspace, FrontDesk));

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ReconcileAsync(Tenant.PlatformTenantId)));
        await ReconcileAsync(Tenant.PlatformTenantId);
        Assert.Equal([ViewPayments, ViewRoles], await PermissionsAsync(workspace, FrontDesk));
        Assert.Empty(await PendingAsync(workspace));
    }

    [Fact]
    public async Task ChangingATemplateWidensNoRoleUntilItIsAppliedAgain()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        var template = await TemplateAsync(vendor, optional: []);
        var (administrator, _) = await AccountAsync(workspace, AdministratorRole);
        using var administratorClient = administrator;
        await ApplyAsync(administrator, template);

        template = await SendAsync<CatalogueEntryResponse>(vendor, HttpMethod.Put, $"{CataloguePath("iam")}/{template.Id}",
            new SaveCatalogueEntryRequest(template.Key, template.Kind, template.Title, PermissionKeys: template.PermissionKeys,
                ExpectedVersion: template.Version, OptionalPermissionKeys: [ViewPayments]));

        await EnableAsync(vendor, workspace, Payments);
        Assert.Equal([ViewRoles], await PermissionsAsync(workspace, FrontDesk));

        await ApplyAsync(administrator, template);
        Assert.Equal([ViewPayments, ViewRoles], await PermissionsAsync(workspace, FrontDesk));
    }

    [Fact]
    public async Task AWithdrawnOptionalPermissionIsNotGranted()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        var template = await TemplateAsync(vendor);
        var (administrator, _) = await AccountAsync(workspace, AdministratorRole);
        using var administratorClient = administrator;
        await ApplyAsync(administrator, template);

        await SendAsync<CatalogueEntryResponse>(vendor, HttpMethod.Put, $"{CataloguePath("iam")}/{template.Id}",
            new SaveCatalogueEntryRequest(template.Key, template.Kind, template.Title, PermissionKeys: template.PermissionKeys,
                ExpectedVersion: template.Version));

        await EnableAsync(vendor, workspace, Payments);

        Assert.Equal([ViewRoles], await PermissionsAsync(workspace, FrontDesk));
    }

    [Fact]
    public async Task OtherUnavailablePermissionsAreStillRefused()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        var template = await TemplateAsync(vendor);
        var (administrator, _) = await AccountAsync(workspace, AdministratorRole);
        var (_, colleagueId) = await AccountAsync(workspace, role: null);
        using var administratorClient = administrator;
        var role = await ApplyAsync(administrator, template);

        // Optional, but not held: saving the role must not grant it while its module is off.
        await RefusedAsync(administrator, HttpMethod.Put, $"{RolesPath}/{role.Id}/permissions",
            new UpdateRolePermissionsRequest([ViewRoles, ViewPayments]));

        Assert.Equal([ViewRoles], await PermissionsAsync(workspace, FrontDesk));

        // Held, but not listed by the template.
        await AddPermissionAsync(workspace, FrontDesk, "payments.create");
        await RefusedAsync(administrator, HttpMethod.Put, $"/api/v1/iam/admin/users/{colleagueId}/roles", new UpdateUserRolesRequest([FrontDesk]));
        await RefusedAsync(administrator, HttpMethod.Put, $"{RolesPath}/{role.Id}/permissions",
            new UpdateRolePermissionsRequest([ViewRoles, "payments.create"]));

        // Held by a role without a template.
        var custom = await SendAsync<AdminRoleListResponse>(administrator, HttpMethod.Post, RolesPath, new CreateRoleRequest("Custom Reader"));
        await AddPermissionAsync(workspace, custom.Name, ViewRoles);
        await AddPermissionAsync(workspace, custom.Name, ViewPayments);
        await RefusedAsync(administrator, HttpMethod.Put, $"/api/v1/iam/admin/users/{colleagueId}/roles", new UpdateUserRolesRequest([custom.Name]));
    }

    [Fact]
    public async Task TheOperatorSeesWhichRolesGainPermissionsBeforeEnablingAModule()
    {
        using var vendor = await VendorAsync();
        var workspace = await WorkspaceAsync(vendor);
        var template = await TemplateAsync(vendor);
        var (administrator, _) = await AccountAsync(workspace, AdministratorRole);
        using var administratorClient = administrator;
        await ApplyAsync(administrator, template);
        var before = await PermissionsAsync(workspace, AdministratorRole);
        var path = $"{ModulesPath(workspace)}/{Payments}/access-preview";

        var preview = await SendAsync<ModuleAccessPreviewResponse>(vendor, HttpMethod.Get, path, null);
        Assert.True(preview.CanListRoles);
        Assert.Equal([AdministratorRole, FrontDesk], preview.Roles.Select(role => role.RoleName));
        var title = await TitleAsync(ViewPayments);
        Assert.Equal([title], preview.Roles[1].Permissions);
        Assert.Equal((await CatalogueAsync(Payments)).Length, preview.Roles[0].Permissions.Count);

        // Looking changes nothing.
        Assert.Equal([ViewRoles], await PermissionsAsync(workspace, FrontDesk));
        Assert.Equal(before, await PermissionsAsync(workspace, AdministratorRole));
        Assert.Equal([ViewPayments], await PendingAsync(workspace));

        await EnableAsync(vendor, workspace, Payments);
        Assert.Empty((await SendAsync<ModuleAccessPreviewResponse>(vendor, HttpMethod.Get, path, null)).Roles);

        // Only platform operators may look, and another stamp's host cannot list the roles.
        using var refused = await administrator.GetAsync(path);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        IWorkspaceAdministratorAccess elsewhere = ActivatorUtilities.CreateInstance<WorkspaceAdministratorAccess>(scope.ServiceProvider,
            Options.Create(new OrgSettings { DeploymentStampId = Guid.CreateVersion7() }));

        Assert.False((await elsewhere.PreviewAsync(workspace, Payments, CancellationToken.None)).CanListRoles);
    }

    private static string CataloguePath(string module)
    {
        return $"/api/v1/control-plane/modules/{module}/catalogue";
    }

    private static Task<CatalogueEntryResponse> TemplateAsync(HttpClient vendor, string[]? optional = null)
    {
        return SendAsync<CatalogueEntryResponse>(vendor, HttpMethod.Post, CataloguePath("iam"),
            new SaveCatalogueEntryRequest($"front-desk-{Guid.CreateVersion7():N}", "RoleTemplate", FrontDesk, ShowInNavigation: false,
                PermissionKeys: [ViewRoles], OptionalPermissionKeys: optional ?? [" Payments.View "]));
    }

    private static Task<AdminRoleListResponse> ApplyAsync(HttpClient administrator, CatalogueEntryResponse template)
    {
        return SendAsync<AdminRoleListResponse>(administrator, HttpMethod.Post, $"{RolesPath}/apply-template",
            new ApplyRoleTemplateRequest(template.Key, FrontDesk, template.Version));
    }

    private static Task<UserRolesResponse> AssignAsync(HttpClient administrator, string userId, params string[] roles)
    {
        return SendAsync<UserRolesResponse>(administrator, HttpMethod.Put, $"/api/v1/iam/admin/users/{userId}/roles", new UpdateUserRolesRequest(roles));
    }

    private static async Task RefusedAsync(HttpClient client, HttpMethod method, string path, object body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        using var response = await client.SendAsync(request);
        Assert.False((await response.Content.ReadFromJsonAsync<AppResponse<object>>())!.IsSuccess);
    }

    private async Task AssignModuleWithoutGrantAsync(Guid tenantId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ControlPlaneDBContext>();
        context.TenantModules.Add(new TenantModule { TenantId = tenantId, ModuleKey = Payments, CreatedBy = "test" });
        await context.SaveChangesAsync();
    }

    private async Task AddPermissionAsync(Guid tenantId, string roleName, string permission)
    {
        await using var scope = Scope(tenantId);
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
        var role = await roles.FindByNameAsync(roleName);
        Assert.True((await roles.AddClaimAsync(role!, new Claim("permission", permission))).Succeeded);
    }

    private async Task<string[]> PendingAsync(Guid tenantId)
    {
        await using var scope = Scope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<IamDBContext>().Roles
            .Where(role => role.TenantId == tenantId && role.Name == FrontDesk)
            .Select(role => role.PendingOptionalPermissionKeys).SingleAsync();
    }

    private async Task<string> TitleAsync(string permission)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ControlPlaneDBContext>().ModuleCatalogue
            .Where(entry => entry.Key == permission).Select(entry => entry.Title).SingleAsync();
    }
}
