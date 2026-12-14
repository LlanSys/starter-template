using ST.Domain.Shared;
using ST.Domain.Shared.Contracts.Common;
using System;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;

using ST.Domain.Features.ControlPlane.Tenants.Enums;

namespace ST.Domain.Features.ControlPlane.Tenants.Entities;

public class Tenant : IAuditable, IHasDomainEvents
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>The workspace's URL-safe slug, stored trimmed and lowercase (<see cref="TenantKeys.NormalizeIdentifier"/>).</summary>
    public required string Identifier
    {
        get; set => field = TenantKeys.NormalizeIdentifier(value);
    }
    public required string DisplayName
    {
        get; set;
    }
    /// <summary>The workspace's host name, stored trimmed and lowercase without a trailing dot (<see cref="TenantKeys.NormalizeHostName"/>).</summary>
    public required string HostName
    {
        get; set => field = TenantKeys.NormalizeHostName(value);
    }
    public string? ContactEmail
    {
        get; set;
    }
    /// <summary>
    /// The vendor's number for the customer that owns this workspace, the same in every product the customer uses.
    /// Every customer workspace has one. It is a label for matching records and never grants access.
    /// One customer may own several workspaces.
    /// </summary>
    public string? CustomerReference
    {
        get; private set;
    }
    public string? ClientOrigin
    {
        get; set;
    }
    public string? DedicatedFrontendOrigin
    {
        get; set;
    }
    public string? EffectiveClientOrigin => DedicatedFrontendOrigin ?? ClientOrigin;
    public bool IsDemo
    {
        get; set;
    }
    public int DemoFixtureVersion
    {
        get; set;
    }
    public DateTimeOffset? DemoResetAt
    {
        get; set;
    }
    public int WorkspaceVersion
    {
        get; set;
    }
    public DateTimeOffset? WorkspaceInitializedAt
    {
        get; set;
    }
    public string? AdministratorUserId
    {
        get; set;
    }
    public string? AdministratorEmail
    {
        get; set;
    }
    public DateTimeOffset? InvitationSentAt
    {
        get; set;
    }
    public int MaxUsers
    {
        get; set;
    }
    public SubscriptionTier SubscriptionTier
    {
        get; set;
    }
    public TenantStatus Status { get; set; } = TenantStatus.PendingApproval;

    public static readonly Guid PlatformTenantId = Guid.Parse("0194f700-0000-7000-8000-000000000001");

    public DateTimeOffset? SessionsInvalidBefore
    {
        get; private set;
    }
    public Guid? ProvisioningOperationId
    {
        get; private set;
    }
    public DateTimeOffset? ProvisioningDeadline
    {
        get; private set;
    }
    public Guid? WorkspaceSetupLeaseId
    {
        get; private set;
    }
    public DateTimeOffset? WorkspaceSetupLeaseUntil
    {
        get; private set;
    }
    public DateTimeOffset? KycApprovedAt
    {
        get; private set;
    }
    public string? KycApprovedBy
    {
        get; private set;
    }
    public string? KycEvidenceReference
    {
        get; private set;
    }

    public bool IsCustomerWorkspace => !IsDemo && Id != PlatformTenantId;
    public bool CanProvision => !IsCustomerWorkspace || KycApprovedAt.HasValue;
    public bool CanInviteAdministrator => IsCustomerWorkspace && KycApprovedAt.HasValue && Status == TenantStatus.Active;

    public void SetCustomerReference(string reference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);

        if (!IsCustomerWorkspace)
        {
            throw new InvalidOperationException("Only customer workspaces can have a customer reference.");
        }

        CustomerReference = reference.Trim().ToUpperInvariant();
    }

    public void Approve(string actorId, DateTimeOffset now, string? evidenceReference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        if (IsCustomerWorkspace)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(evidenceReference);

            if (evidenceReference.Trim().Length > 256)
            {
                throw new ArgumentException("The evidence reference must be at most 256 characters.", nameof(evidenceReference));
            }

            if (KycApprovedAt.HasValue)
            {
                throw new InvalidOperationException("KYC is already approved.");
            }

            KycApprovedAt = now;
            KycApprovedBy = actorId;
            KycEvidenceReference = evidenceReference.Trim();
        }
        else if (Status != TenantStatus.PendingApproval)
        {
            throw new InvalidOperationException("The platform workspace is already initialized.");
        }

        if (Status == TenantStatus.PendingApproval)
        {
            Status = TenantStatus.PendingProvisioning;
        }

        UpdatedBy = actorId;
        UpdatedAt = now;
    }

    public bool IsProvisioningExpired(DateTimeOffset now)
    {
        return Status == TenantStatus.Provisioning
            && (ProvisioningOperationId is null || (ProvisioningDeadline is { } deadline && deadline <= now));
    }

    public Guid BeginProvisioning(DateTimeOffset now, TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        MarkAsProvisioning();
        ProvisioningOperationId = Guid.CreateVersion7();
        ProvisioningDeadline = now.Add(timeout);
        return ProvisioningOperationId.Value;
    }

    public void RetryProvisioning(DateTimeOffset? now = null)
    {
        if (!CanProvision || (Status != TenantStatus.ProvisioningFailed
            && !(now.HasValue && IsProvisioningExpired(now.Value))))
        {
            throw new InvalidOperationException("Only approved workspaces with failed provisioning can retry.");
        }

        Status = TenantStatus.PendingProvisioning;
    }

    public void MarkAsProvisioning()
    {
        if (!CanProvision || Status != TenantStatus.PendingProvisioning)
        {
            throw new InvalidOperationException($"Cannot start provisioning from status {Status}");
        }

        Status = TenantStatus.Provisioning;
    }

    public void MarkAsActive()
    {
        if (!CanProvision || Status is not (TenantStatus.PendingProvisioning or TenantStatus.Provisioning))
        {
            throw new InvalidOperationException($"Cannot activate tenant from status {Status}");
        }

        Status = TenantStatus.Active;
    }

    public void Reactivate(DateTimeOffset now)
    {
        if (!CanProvision || Status != TenantStatus.Suspended)
        {
            throw new InvalidOperationException("Only an approved suspended workspace can be reactivated.");
        }

        SessionsInvalidBefore = now;
        Status = TenantStatus.Active;
    }

    public bool TryBeginWorkspaceSetup(Guid leaseId, DateTimeOffset now)
    {
        if (leaseId == Guid.Empty || Status != TenantStatus.Active || !CanProvision
            || WorkspaceSetupLeaseUntil > now)
        {
            return false;
        }

        WorkspaceSetupLeaseId = leaseId;
        WorkspaceSetupLeaseUntil = now.AddMinutes(2);
        return true;
    }

    public void CompleteWorkspaceSetup(Guid leaseId, DateTimeOffset now)
    {
        if (Status != TenantStatus.Active || !CanProvision
            || WorkspaceSetupLeaseId != leaseId || WorkspaceSetupLeaseUntil <= now)
        {
            throw new InvalidOperationException("The workspace setup lease is unavailable.");
        }

        WorkspaceVersion = 1;
        WorkspaceInitializedAt ??= now;
        WorkspaceSetupLeaseId = null;
        WorkspaceSetupLeaseUntil = null;
    }

    public void Suspend()
    {
        if (Status != TenantStatus.Active)
        {
            throw new InvalidOperationException($"Cannot suspend tenant from status {Status}");
        }

        Status = TenantStatus.Suspended;
    }

    public void MarkAsProvisioningFailed()
    {
        Status = TenantStatus.ProvisioningFailed;
    }
    private readonly List<IDomainEvent> _domainEvents = [];
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    public void RaiseDomainEvent(IDomainEvent domainEvent)
    {
        _domainEvents.Add(domainEvent);
    }

    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }

    public Guid DeploymentStampId
    {
        get; set;
    }
    public Guid? ExclusiveStampId
    {
        get; set;
    }
    public DeploymentStamp? DeploymentStamp
    {
        get; set;
    }

    public string? DatabaseProvider
    {
        get; set;
    }
    public string? DatabaseConnectionString
    {
        get; set;
    }

    public ICollection<TenantModule> Modules { get; set; } = [];

    public DateTimeOffset CreatedAt
    {
        get; set;
    }
    public required string CreatedBy
    {
        get; set;
    }
    public DateTimeOffset? UpdatedAt
    {
        get; set;
    }
    public string? UpdatedBy
    {
        get; set;
    }

    [Timestamp]
    [SuppressMessage("Performance", "CA1819:Properties should not return arrays",
        Justification = "Required by Entity Framework Core for optimistic concurrency control")]
    public byte[] RowVersion { get; set; } = [];
}
