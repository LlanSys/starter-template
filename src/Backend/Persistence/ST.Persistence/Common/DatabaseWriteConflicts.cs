// <db:SqlServer>
using Microsoft.Data.SqlClient;
// </db:SqlServer>
using Microsoft.EntityFrameworkCore;
// <db:PostgreSql>
using Npgsql;
// </db:PostgreSql>
using ST.Domain.Shared.Contracts.Common;

namespace ST.Persistence.Common;

/// <summary>Recognises row-version and unique-index conflicts for the configured database provider.</summary>
public sealed class DatabaseWriteConflicts : IWriteConflicts
{
    public bool IsConflict(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is DbUpdateConcurrencyException)
        {
            return true;
        }

        if (exception is not DbUpdateException { InnerException: { } inner })
        {
            return false;
        }

        var conflict = false;
        // <db:PostgreSql>
        conflict |= inner is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
        // </db:PostgreSql>
        // <db:SqlServer>
        conflict |= inner is SqlException { Number: 2601 or 2627 };
        // </db:SqlServer>
        return conflict;
    }
}
