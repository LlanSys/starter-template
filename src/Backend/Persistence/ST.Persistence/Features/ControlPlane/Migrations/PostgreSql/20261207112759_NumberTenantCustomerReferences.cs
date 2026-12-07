using Microsoft.EntityFrameworkCore.Migrations;
using ST.Domain.Features.ControlPlane.Tenants;
using ST.Domain.Shared;

#nullable disable

namespace ST.Persistence.Features.ControlPlane.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class NumberTenantCustomerReferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "CustomerNumbers");

            // Numbers existing customer workspaces in the order they joined, then continues the sequence after them.
            var code = ProductIdentity.ProductCode;
            var remainder = CustomerReferenceFormat.ProductCodeRemainder(code);

            migrationBuilder.Sql($$"""
                WITH "Numbered" AS (
                    SELECT "Id", CAST(EXTRACT(YEAR FROM "CreatedAt" AT TIME ZONE 'UTC') AS bigint) % 100 AS "JoinedYear",
                        ROW_NUMBER() OVER (ORDER BY "CreatedAt", "Id") AS "Number"
                    FROM "Tenants"
                    WHERE "CustomerReference" IS NULL AND NOT "IsDemo" AND "Id" <> '0194f700-0000-7000-8000-000000000001'),
                "Updated" AS (
                    UPDATE "Tenants" t
                    SET "CustomerReference" = '{{code}}-' || to_char(n."JoinedYear", 'FM00') || '-' || to_char(n."Number", 'FM00000') || '-' ||
                        to_char(98 - ((CAST({{remainder}} AS bigint) * 10000000 + n."JoinedYear" * 100000 + n."Number") * 100) % 97, 'FM00')
                    FROM "Numbered" n
                    WHERE t."Id" = n."Id"
                    RETURNING 1)
                SELECT setval('"CustomerNumbers"', (SELECT COUNT(*) FROM "Updated") + 1, false);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropSequence(
                name: "CustomerNumbers");
        }
    }
}
