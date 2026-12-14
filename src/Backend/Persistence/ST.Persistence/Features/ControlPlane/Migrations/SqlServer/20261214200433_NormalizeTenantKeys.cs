using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ST.Persistence.Features.ControlPlane.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class NormalizeTenantKeys : Migration
    {
        // Trimmed, lowercase and without trailing dots: SQL Server before 2022 has no RTRIM(value, characters).
        private const string NormalizedHostName = """
            LOWER(CASE WHEN PATINDEX('%[^.]%', REVERSE(LTRIM(RTRIM([HostName])))) = 0 THEN N''
                ELSE LEFT(LTRIM(RTRIM([HostName])), LEN(LTRIM(RTRIM([HostName]))) - PATINDEX('%[^.]%', REVERSE(LTRIM(RTRIM([HostName])))) + 1) END)
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A tenant's identifier and host name are machine keys with one stored form: trimmed and lowercase, and a host
            // name without a trailing dot (TenantKeys). Rows written before that rule are normalized here. Two rows that
            // would then hold the same key stop the upgrade, because they are different customers and only a person can
            // choose the new name. The comparisons use a binary collation, since the default one ignores case, and compare
            // lengths, since SQL Server ignores trailing spaces when it compares text.
            migrationBuilder.Sql($"""
                IF EXISTS (SELECT 1 FROM [Tenants] GROUP BY LOWER(LTRIM(RTRIM([Identifier]))) HAVING COUNT(*) > 1)
                    THROW 51010, 'Two workspaces have identifiers that differ only in case or spaces. Rename one before upgrading.', 1;
                IF EXISTS (SELECT 1 FROM [Tenants] GROUP BY {NormalizedHostName} HAVING COUNT(*) > 1)
                    THROW 51011, 'Two workspaces have host names that differ only in case, spaces or a trailing dot. Rename one before upgrading.', 1;
                UPDATE [Tenants] SET [Identifier] = LOWER(LTRIM(RTRIM([Identifier])))
                    WHERE [Identifier] COLLATE Latin1_General_BIN2 <> LOWER(LTRIM(RTRIM([Identifier]))) COLLATE Latin1_General_BIN2
                        OR DATALENGTH([Identifier]) <> DATALENGTH(LTRIM(RTRIM([Identifier])));
                UPDATE [Tenants] SET [HostName] = {NormalizedHostName}
                    WHERE [HostName] COLLATE Latin1_General_BIN2 <> {NormalizedHostName} COLLATE Latin1_General_BIN2
                        OR DATALENGTH([HostName]) <> DATALENGTH({NormalizedHostName});
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The original case of each key is not kept, and the lowercase form is valid for the earlier code.
        }
    }
}
