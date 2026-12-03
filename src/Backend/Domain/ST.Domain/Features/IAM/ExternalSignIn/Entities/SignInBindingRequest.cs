using System.Diagnostics.CodeAnalysis;
using ST.Domain.Shared.Contracts.Common;
using ST.Domain.Shared.Entities;

namespace ST.Domain.Features.IAM.ExternalSignIn.Entities;

/// <summary>
/// A workspace administrator's request to bind a directory: the first of the two binding gates. Its ticket is shown
/// once and stored only as a hash. It can be forwarded to the customer's directory administrator, is single use,
/// expires, and is revoked by soft delete.
/// </summary>
public sealed class SignInBindingRequest : BaseEntity, ISoftDeletable
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private SignInBindingRequest()
    {
    }

    [SetsRequiredMembers]
    public SignInBindingRequest(Guid tenantId, string provider, string ticketHash, string requestedByUserId,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(ticketHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestedByUserId);

        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("A binding request requires a workspace.", nameof(tenantId));
        }

        TenantId = tenantId;
        Provider = provider;
        TicketHash = ticketHash;
        RequestedByUserId = requestedByUserId;
        RequestedAt = now;
        ExpiresAt = now.Add(Lifetime);
        CreatedBy = requestedByUserId;
        CreatedAt = now;
    }

    public string Provider { get; private set; } = string.Empty;
    public string TicketHash { get; private set; } = string.Empty;
    public string RequestedByUserId { get; private set; } = string.Empty;
    public DateTimeOffset RequestedAt
    {
        get; private set;
    }
    public DateTimeOffset ExpiresAt
    {
        get; private set;
    }
    public DateTimeOffset? ConsumedAt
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

    public bool IsUsable(DateTimeOffset now)
    {
        return !IsDeleted && ConsumedAt is null && now < ExpiresAt;
    }

    public bool TryConsume(DateTimeOffset now)
    {
        if (!IsUsable(now))
        {
            return false;
        }

        ConsumedAt = now;
        return true;
    }

    /// <summary>Revokes an unused request. Revocation is a soft delete.</summary>
    public void MarkAsDeleted(string deletedBy, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deletedBy);
        IsDeleted = true;
        DeletedAt = now;
        DeletedBy = deletedBy;
    }
}
