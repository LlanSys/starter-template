using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Domain.Shared.Contracts.Repositories;

namespace ST.Domain.Features.ControlPlane.Tenants.Contracts.Repositories;

public interface ITenantRepository : IRepository<Tenant>
{
    /// <summary>Takes the next customer number. Numbers are never reused, so a failed save leaves a gap.</summary>
    Task<long> NextCustomerNumberAsync(CancellationToken cancellationToken);
}
