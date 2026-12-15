using Microsoft.EntityFrameworkCore;
using ST.Domain.Features.IAM.Users.Entities;
using ST.Persistence.Features.IAM.DataContext;

namespace ST.Tests.Integration.TestFixtures;

/// <summary>
/// Writes roles into a database that is migrated only part of the way, for tests of later migrations. The current model
/// has role columns that schema lacks, so saving through it would fail. The columns used here
/// exist since ModuleCatalogueAndOverrides.
/// </summary>
internal static class EarlierRoles
{
    public static Task InsertAsync(IamDBContext context, AppRole role)
    {
        return context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Roles" ("Id", "TenantId", "Name", "NormalizedName", "TemplateKey", "TemplateVersion", "IsDeleted")
            VALUES ({role.Id}, {role.TenantId}, {role.Name}, {role.NormalizedName}, {role.TemplateKey}, {role.TemplateVersion}, {role.IsDeleted})
            """);
    }
}
