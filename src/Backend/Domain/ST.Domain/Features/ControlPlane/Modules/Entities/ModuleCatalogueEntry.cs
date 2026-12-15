using ST.Domain.Shared;
using ST.Domain.Shared.Contracts.Common;
namespace ST.Domain.Features.ControlPlane.Modules.Entities;
public sealed class ModuleCatalogueEntry : IAuditable
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    private string _moduleKey = string.Empty;
    private string[] _optionalPermissionKeys = [];
    public required string ModuleKey { get => _moduleKey; set => _moduleKey = ModuleKeys.Normalize(value); }
    public required string Key { get; set; }
    public required string Title { get; set; }
    public ModuleCatalogueKind Kind { get; set; }
    public string Path { get; set; } = "";
    public string? ParentKey { get; set; }
    public string Icon { get; set; } = "Menu";
    public string Placement { get; set; } = "Sidebar";
    public int DisplayOrder { get; set; }
    public bool ShowInNavigation { get; set; } = true;
    public string[] PermissionKeys { get; set; } = [];

    /// <summary>
    /// For a role template: permissions of any module, granted only while their module is available. A template works
    /// without them; <see cref="PermissionKeys"/> are the ones it cannot work without.
    /// </summary>
    public string[] OptionalPermissionKeys
    {
        get => _optionalPermissionKeys;
        set => _optionalPermissionKeys = PermissionKeySet.Normalize(value);
    }

    public string[] RoleNames { get; set; } = [];
    public string? FeatureFlag { get; set; }
    public bool IsActive { get; set; } = true;
    public int Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
