using ST.Domain.Shared.Contracts.Common;

namespace ST.Application.Features.IAM.Users.IntegrationEvents;

/// <summary>
/// A one-time code to email once the request that asked for it has committed. Staged in the outbox, so a request that
/// rolls back never sends its code. The code is single-use, expires in minutes, and only its hash is kept for checking.
/// </summary>
public sealed record EmailOtpRequestedIntegrationEvent(
    string UserId,
    Guid TenantId,
    string Email,
    string FirstName,
    string Code,
    string Purpose,
    DateTimeOffset ExpiresAt,
    DateTimeOffset OccurredAt) : ITenantIntegrationEvent;
