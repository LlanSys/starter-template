using System.Diagnostics.CodeAnalysis;
using ST.Domain.Features.IAM.ExternalSignIn.Enums;
using ST.Domain.Shared.Contracts.Common;
using ST.Domain.Shared.Entities;

namespace ST.Domain.Features.IAM.ExternalSignIn.Entities;

/// <summary>
/// Binds a workspace to a Microsoft Entra directory (<c>tid</c>) or Google Workspace domain (<c>hd</c>). People from
/// that directory may use that provider to sign in to the workspace. One active binding per provider and directory
/// across the whole database; the key always comes from a validated, signed token, never from typed text.
/// </summary>
public sealed class WorkspaceSignInBinding : BaseEntity, ISoftDeletable
{
    private WorkspaceSignInBinding()
    {
    }

    [SetsRequiredMembers]
    public WorkspaceSignInBinding(Guid tenantId, string provider, string directoryKey, string directoryLabel,
        string boundByUserId, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(boundByUserId);

        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("A binding requires a workspace.", nameof(tenantId));
        }

        TenantId = tenantId;
        Provider = provider;
        DirectoryKey = directoryKey;
        DirectoryLabel = string.IsNullOrWhiteSpace(directoryLabel) ? directoryKey : directoryLabel;
        BoundByUserId = boundByUserId;
        BoundAt = now;
        CreatedBy = boundByUserId;
        CreatedAt = now;
    }

    public string Provider { get; private set; } = string.Empty;
    public string DirectoryKey { get; private set; } = string.Empty;
    public string DirectoryLabel { get; private set; } = string.Empty;
    public SignInAccountCreation AccountCreation { get; private set; } = SignInAccountCreation.InviteOnly;
    public string? AutoJoinRoleId
    {
        get; private set;
    }
    public string BoundByUserId { get; private set; } = string.Empty;
    public DateTimeOffset BoundAt
    {
        get; private set;
    }

    /// <summary>Set only when platform staff released the binding to settle a dispute.</summary>
    public string? ReleaseReason
    {
        get; private set;
    }

    public bool IsDeleted
    {
        get; set;
    }
    public DateTimeOffset? DeletedAt
    {
        get; set;
    }
    public string? DeletedBy
    {
        get; set;
    }

    public void MarkAsDeleted(string deletedBy, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deletedBy);
        IsDeleted = true;
        DeletedAt = now;
        DeletedBy = deletedBy;
    }

    /// <summary>
    /// Chooses whether people from this directory who have no account yet get one on first sign-in. Auto-join needs
    /// the role those accounts receive; invite-only clears it.
    /// </summary>
    public void ConfigureAccountCreation(SignInAccountCreation accountCreation, string? autoJoinRoleId, string changedBy,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(changedBy);

        if (!Enum.IsDefined(accountCreation))
        {
            throw new ArgumentOutOfRangeException(nameof(accountCreation));
        }

        var roleId = autoJoinRoleId?.Trim();

        if (accountCreation == SignInAccountCreation.AutoJoin && string.IsNullOrEmpty(roleId))
        {
            throw new ArgumentException("Auto-join needs the role new accounts receive.", nameof(autoJoinRoleId));
        }

        AccountCreation = accountCreation;
        AutoJoinRoleId = accountCreation == SignInAccountCreation.AutoJoin ? roleId : null;
        UpdatedBy = changedBy;
        UpdatedAt = now;
    }

    /// <summary>Platform staff release: a soft delete that records the operator's written reason.</summary>
    public void Release(string releasedBy, DateTimeOffset now, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ReleaseReason = reason.Trim();
        MarkAsDeleted(releasedBy, now);
    }
}
