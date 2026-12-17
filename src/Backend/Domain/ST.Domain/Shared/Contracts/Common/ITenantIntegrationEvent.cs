namespace ST.Domain.Shared.Contracts.Common;

/// <summary>
/// An integration event that belongs to one workspace. The consumer runs as that workspace, so reads and writes
/// stay inside its data. An event without this marker runs as the host's default workspace.
/// </summary>
public interface ITenantIntegrationEvent : IIntegrationEvent
{
    Guid TenantId { get; }
}
