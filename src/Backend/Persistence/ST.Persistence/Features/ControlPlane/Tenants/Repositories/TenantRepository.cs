using ST.Domain.Features.ControlPlane.Tenants.Contracts.Repositories;
using ST.Domain.Features.ControlPlane.Tenants.Entities;
using ST.Persistence.Common;
using ST.Persistence.Common.Repositories;
using ST.Persistence.Features.ControlPlane.DataContext;
using Microsoft.EntityFrameworkCore;
using System.Text;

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

    public IQueryable<Tenant> WhereDisplayNameContains(IQueryable<Tenant> query, string text)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(text);

        // Wildcards typed in the search ("%", "_" and "[") are matched literally.
        const string escape = @"\";
        var literal = new StringBuilder();

        foreach (var character in text.Trim())
        {
            if (character is '\\' or '%' or '_' or '[')
            {
                literal.Append('\\');
            }

            literal.Append(character);
        }

        var pattern = $"%{literal}%";

        // <db:PostgreSql>
        // This provider compares text case-sensitively, so LIKE would miss "acme" in "Acme Ltd": ILIKE ignores case.
        if (_context.Database.IsNpgsql())
        {
            return query.Where(tenant => EF.Functions.ILike(tenant.DisplayName, pattern, escape));
        }
        // </db:PostgreSql>

        // Elsewhere LIKE follows the column's collation, whose default ignores case.
        return query.Where(tenant => EF.Functions.Like(tenant.DisplayName, pattern, escape));
    }
}
