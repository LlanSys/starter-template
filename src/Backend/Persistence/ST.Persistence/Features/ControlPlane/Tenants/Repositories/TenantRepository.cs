using ST.Domain.Features.ControlPlane.Tenants.Contracts.Repositories;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Persistence.Common;
using ST.Persistence.Common.Repositories;
using ST.Persistence.Features.ControlPlane.DataContext;
using Microsoft.EntityFrameworkCore;

namespace ST.Persistence.Features.ControlPlane.Tenants.Repositories;

public class TenantRepository(ControlPlaneDBContext context) : Repository<Tenant>(context), ITenantRepository
{
    private readonly ControlPlaneDBContext _context = context;

    public async Task<long> NextCustomerNumberAsync(CancellationToken cancellationToken)
    {
        var sql = string.Empty;

        // <db:SqlServer>
        if (_context.Database.IsSqlServer())
        {
            sql = "SELECT NEXT VALUE FOR [CustomerNumbers] AS [Value]";
        }
        // </db:SqlServer>
        // <db:PostgreSql>
        if (_context.Database.IsNpgsql())
        {
            sql = "SELECT nextval('\"CustomerNumbers\"') AS \"Value\"";
        }
        // </db:PostgreSql>

        var numbers = await _context.Database.SqlQueryRaw<long>(sql).ToListAsync(cancellationToken).ConfigureAwait(false);

        return numbers.Single();
    }

    public IQueryable<Tenant> WhereDisplayNameContains(IQueryable<Tenant> query, string text) =>
        query.WhereAnyContains(_context, text, tenant => tenant.DisplayName);
}
