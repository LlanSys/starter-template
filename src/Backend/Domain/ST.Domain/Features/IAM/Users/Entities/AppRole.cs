using ST.Domain.Shared;
using ST.Domain.Shared.Contracts.Common;
using Microsoft.AspNetCore.Identity;

namespace ST.Domain.Features.IAM.Users.Entities;

public sealed class AppRole : IdentityRole, ISoftDeletable
{
    private string? _moduleKey;
    private string[] _pendingOptionalPermissionKeys = [];

    /// <summary>The module a template role belongs to, stored in the form <see cref="ModuleKeys.Normalize"/> gives.</summary>
    public string? ModuleKey { get => _moduleKey; set => _moduleKey = ModuleKeys.NormalizeOptional(value); }
    public string? TemplateKey { get; set; }
    public int TemplateVersion { get; set; }

    /// <summary>
    /// Optional permissions the applied template offered while their module was unavailable. Each is granted once, when
    /// its module becomes available, and then leaves this list, so a permission an administrator removes stays removed.
    /// </summary>
    public string[] PendingOptionalPermissionKeys
    {
        get => _pendingOptionalPermissionKeys;
        set => _pendingOptionalPermissionKeys = PermissionKeySet.Normalize(value);
    }

    public Guid TenantId { get; set; }
    public bool IsDeleted { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public string? DeletedBy { get; set; }

    public void MarkAsDeleted(string deletedBy, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deletedBy);

        IsDeleted = true;
        DeletedAt = now;
        DeletedBy = deletedBy;
    }
}
