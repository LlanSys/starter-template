namespace ST.Infrastructure.Contracts.Implementations.Common;

/// <summary>
/// The workspace and actor that background work runs as: a queued Quartz job, a message consumer, a per-workspace
/// worker or an outbox delivery pass. It is scoped, so each scope has its own, and it can be set once: work that
/// began in one workspace can never be re-pointed at another inside the same scope. The tenant and actor providers
/// read it before the HTTP request, so a background scope never falls back to the host's default workspace.
/// </summary>
public sealed class BackgroundExecutionContext
{
    public Guid? TenantId { get; private set; }

    public string? ActorId { get; private set; }

    public void Initialize(Guid tenantId, string actorId)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("A background workspace is required.", nameof(tenantId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);

        if (TenantId.HasValue)
        {
            throw new InvalidOperationException("A background execution scope cannot be reassigned.");
        }

        TenantId = tenantId;
        ActorId = actorId;
    }
}
