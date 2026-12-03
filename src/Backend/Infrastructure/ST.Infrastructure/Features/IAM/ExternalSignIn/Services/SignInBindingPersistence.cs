// <db:SqlServer>
using Microsoft.Data.SqlClient;
// </db:SqlServer>
using Microsoft.EntityFrameworkCore;
// <db:PostgreSql>
using Npgsql;
// </db:PostgreSql>

namespace ST.Infrastructure.Features.IAM.ExternalSignIn.Services;

internal static class SignInBindingPersistence
{
    /// <summary>True when the save hit the one-binding-per-directory unique index.</summary>
    internal static bool IsUniqueViolation(DbUpdateException exception)
    {
        var duplicate = false;
        // <db:SqlServer>
        duplicate |= exception.InnerException is SqlException { Number: 2601 or 2627 };
        // </db:SqlServer>
        // <db:PostgreSql>
        duplicate |= exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
        // </db:PostgreSql>
        return duplicate;
    }
}
