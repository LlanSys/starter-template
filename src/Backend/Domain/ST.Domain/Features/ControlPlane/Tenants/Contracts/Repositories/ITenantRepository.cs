using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Domain.Shared.Contracts.Repositories;

namespace ST.Domain.Features.ControlPlane.Tenants.Contracts.Repositories;

public interface ITenantRepository : IRepository<Tenant>
{
    /// <summary>Takes the next customer number. Numbers are never reused, so a failed save leaves a gap.</summary>
    Task<long> NextCustomerNumberAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Narrows <paramref name="query"/> to tenants whose display name contains <paramref name="text"/>, ignoring case on
    /// every database provider. The display name is kept as typed; the provider does the case-insensitive match.
    /// </summary>
    IQueryable<Tenant> WhereDisplayNameContains(IQueryable<Tenant> query, string text);
}
