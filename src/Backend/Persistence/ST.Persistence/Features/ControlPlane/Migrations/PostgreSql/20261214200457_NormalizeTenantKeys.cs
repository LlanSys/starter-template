using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ST.Persistence.Features.ControlPlane.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class NormalizeTenantKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A tenant's identifier and host name are machine keys with one stored form: trimmed and lowercase, and a host
            // name without a trailing dot (TenantKeys). Rows written before that rule are normalized here. Two rows that
            // would then hold the same key stop the upgrade, because they are different customers and only a person can
            // choose the new name.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM "Tenants" GROUP BY lower(btrim("Identifier")) HAVING count(*) > 1) THEN
                    RAISE EXCEPTION 'Two workspaces have identifiers that differ only in case or spaces. Rename one before upgrading.';
                END IF;
                IF EXISTS (SELECT 1 FROM "Tenants" GROUP BY rtrim(lower(btrim("HostName")), '.') HAVING count(*) > 1) THEN
                    RAISE EXCEPTION 'Two workspaces have host names that differ only in case, spaces or a trailing dot. Rename one before upgrading.';
                END IF;
                END $$;
                UPDATE "Tenants" SET "Identifier" = lower(btrim("Identifier")) WHERE "Identifier" <> lower(btrim("Identifier"));
                UPDATE "Tenants" SET "HostName" = rtrim(lower(btrim("HostName")), '.') WHERE "HostName" <> rtrim(lower(btrim("HostName")), '.');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The original case of each key is not kept, and the lowercase form is valid for the earlier code.
        }
    }
}
