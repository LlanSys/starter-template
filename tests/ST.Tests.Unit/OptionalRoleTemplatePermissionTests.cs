using NSubstitute;
using ST.Application.Features.ControlPlane.Modules;
using ST.Domain.Features.ControlPlane.Contracts;
using ST.Domain.Features.ControlPlane.Modules.Entities;
using ST.Domain.Features.IAM.Users.Entities;
using ST.SharedKernel.Features.ControlPlane.Modules.Dtos;

namespace ST.Tests.Unit;

/// <summary>The rules for role-template permissions that count only while their module is available.</summary>
public sealed class OptionalRoleTemplatePermissionTests
{
    [Fact]
    public void OptionalKeysHaveOneStoredForm()
    {
        string[] written = [" Loans.Repay ", "loans.repay", "", "BANKING.View"];
        string[] stored = ["loans.repay", "banking.view"];

        Assert.Equal(stored, Entry("teller", ModuleCatalogueKind.RoleTemplate, "banking", optional: written).OptionalPermissionKeys);
        Assert.Equal(stored, new AppRole { PendingOptionalPermissionKeys = written }.PendingOptionalPermissionKeys);
    }

    [Fact]
    public void ATemplateStaysAvailableWithoutItsOptionalModuleButNotWithoutARequiredPermission()
    {
        var access = Access("banking");

        Assert.True(access.EntryAvailable(Entry("teller", ModuleCatalogueKind.RoleTemplate, "banking", ["banking.view"], ["loans.repay"])));
        Assert.False(access.EntryAvailable(Entry("teller", ModuleCatalogueKind.RoleTemplate, "banking", ["loans.repay"])));
    }

    [Theory]
    [InlineData("teller", "loans.repay", true)]
    [InlineData("TELLER", "Loans.Repay", true)]
    [InlineData("teller", "loans.approve", false)]
    [InlineData("teller", "banking.view", false)]
    [InlineData("teller", "loans.unknown", false)]
    [InlineData("teller", "control_plane.access", false)]
    [InlineData("unknown", "loans.repay", false)]
    [InlineData(null, "loans.repay", false)]
    public void OnlyAnUnavailablePermissionTheTemplateListsAsOptionalIsDormant(string? template, string key, bool expected)
    {
        Assert.Equal(expected, Access("banking").IsDormantOptional(template, key));
    }

    [Fact]
    public void AnAvailableOptionalPermissionIsNotDormant()
    {
        Assert.False(Access("banking", "loans").IsDormantOptional("teller", "loans.repay"));
    }

    [Theory]
    [InlineData("RoleTemplate", "control_plane.access")]
    [InlineData("RoleTemplate", " Control_Plane.Access ")]
    [InlineData("RoleTemplate", "loans.unknown")]
    [InlineData("RoleTemplate", "loans.retired")]
    [InlineData("Page", "loans.repay")]
    [InlineData("Permission", "loans.repay")]
    public async Task TheCatalogueRefusesOptionalPermissionsThatCannotApply(string kind, string optional)
    {
        var unit = Unit();

        var response = await SaveAsync(unit, kind, optional);

        Assert.False(response.IsSuccess);
        await unit.Catalogue.DidNotReceive().CreateAsync(Arg.Any<ModuleCatalogueEntry>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheCatalogueAcceptsOptionalPermissionsOfAModuleTheTemplateDoesNotDependOn()
    {
        var response = await SaveAsync(Unit(), "RoleTemplate", " Loans.Repay", "loans.repay", "banking.view");

        Assert.True(response.IsSuccess, response.Message);
        Assert.Equal(["banking.view"], response.Data!.PermissionKeys);
        // "banking.view" is required, so it is not optional as well.
        Assert.Equal(["loans.repay"], response.Data.OptionalPermissionKeys);
    }

    private static Task<SharedKernel.Dtos.Common.AppResponse<CatalogueEntryResponse>> SaveAsync(IControlPlaneUnitOfWork unit, string kind, params string[] optional)
    {
        return new SaveCatalogueEntryHandler(unit, TimeProvider.System).Handle(new SaveCatalogueEntryCommand("banking", null,
            new SaveCatalogueEntryRequest("cashier", kind, "Cashier", PermissionKeys: ["banking.view"], OptionalPermissionKeys: optional),
            "operator"), CancellationToken.None);
    }

    private static IControlPlaneUnitOfWork Unit()
    {
        var unit = Substitute.For<IControlPlaneUnitOfWork>();
        unit.Modules.ListAsync(Arg.Any<Func<IQueryable<ModuleDefinition>, IQueryable<ModuleDefinition>>?>(), Arg.Any<CancellationToken>())
            .Returns([
                new ModuleDefinition { Key = "banking", Name = "Banking", CreatedBy = "test" },
                new ModuleDefinition { Key = "loans", Name = "Loans", CreatedBy = "test" }
            ]);

        unit.Catalogue.ListAsync(Arg.Any<Func<IQueryable<ModuleCatalogueEntry>, IQueryable<ModuleCatalogueEntry>>?>(), Arg.Any<CancellationToken>())
            .Returns([.. Catalogue]);

        return unit;
    }

    private static IReadOnlyList<ModuleCatalogueEntry> Catalogue =>
    [
        Entry("banking.view", ModuleCatalogueKind.Permission, "banking"),
        Entry("loans.repay", ModuleCatalogueKind.Permission, "loans"),
        Entry("loans.approve", ModuleCatalogueKind.Permission, "loans"),
        Entry("loans.retired", ModuleCatalogueKind.Permission, "loans", active: false),
        Entry("teller", ModuleCatalogueKind.RoleTemplate, "banking", ["banking.view"], ["loans.repay", "loans.unknown", "control_plane.access"])
    ];

    private static EffectiveModuleAccess Access(params string[] modules)
    {
        return new EffectiveModuleAccess
        {
            Modules = modules.ToHashSet(StringComparer.OrdinalIgnoreCase),
            Catalogue = Catalogue,
            EnabledFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        };
    }

    private static ModuleCatalogueEntry Entry(string key, ModuleCatalogueKind kind, string module, string[]? permissions = null,
        string[]? optional = null, bool active = true)
    {
        return new ModuleCatalogueEntry
        {
            Key = key,
            Title = key,
            Kind = kind,
            ModuleKey = module,
            PermissionKeys = permissions ?? [],
            OptionalPermissionKeys = optional ?? [],
            IsActive = active,
            CreatedBy = "test"
        };
    }
}
