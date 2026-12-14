using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ST.Persistence.Features.ControlPlane.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class NormalizeModuleKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Module keys have one stored form, lowercase (ModuleKeys.Normalize). Rows written before that rule may differ
            // only in case, which PostgreSQL treats as different keys: keep one row per case-insensitive key (the active
            // one, then the one already lowercase) and lowercase the rest. The seed rows are updated below.
            migrationBuilder.Sql("""
                DELETE FROM "TenantModules" WHERE "Id" IN (
                    SELECT "Id" FROM (
                        SELECT "Id", ROW_NUMBER() OVER (PARTITION BY "TenantId", lower("ModuleKey")
                            ORDER BY "IsActive" DESC, ("ModuleKey" = lower("ModuleKey")) DESC, "Id") AS "Rank"
                        FROM "TenantModules") AS "Ranked"
                    WHERE "Rank" > 1);
                UPDATE "TenantModules" SET "ModuleKey" = lower("ModuleKey") WHERE "ModuleKey" <> lower("ModuleKey");
                DELETE FROM "ModuleFeatureFlags" WHERE "Id" IN (
                    SELECT "Id" FROM (
                        SELECT "Id", ROW_NUMBER() OVER (PARTITION BY "ScopeTenantId", lower("ModuleKey"), "Key"
                            ORDER BY ("ModuleKey" = lower("ModuleKey")) DESC, "Id") AS "Rank"
                        FROM "ModuleFeatureFlags") AS "Ranked"
                    WHERE "Rank" > 1);
                UPDATE "ModuleFeatureFlags" SET "ModuleKey" = lower("ModuleKey") WHERE "ModuleKey" <> lower("ModuleKey");
                UPDATE "ModuleCatalogue" SET "ModuleKey" = lower("ModuleKey") WHERE "ModuleKey" <> lower("ModuleKey");
                UPDATE "ModuleDefinitions" SET "Key" = lower("Key") WHERE "Key" <> lower("Key");
                """);

            migrationBuilder.UpdateData(
                table: "ModuleDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000011"),
                column: "Key",
                value: "core");

            migrationBuilder.UpdateData(
                table: "ModuleDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000012"),
                column: "Key",
                value: "iam");

            migrationBuilder.UpdateData(
                table: "ModuleDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000013"),
                column: "Key",
                value: "showcase");

            migrationBuilder.UpdateData(
                table: "ModuleDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000014"),
                column: "Key",
                value: "payments");

            migrationBuilder.UpdateData(
                table: "TenantModules",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000002"),
                column: "ModuleKey",
                value: "core");

            migrationBuilder.UpdateData(
                table: "TenantModules",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000003"),
                column: "ModuleKey",
                value: "iam");

            migrationBuilder.UpdateData(
                table: "TenantModules",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000004"),
                column: "ModuleKey",
                value: "shared");

            migrationBuilder.UpdateData(
                table: "TenantModules",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000005"),
                column: "ModuleKey",
                value: "showcase");

            migrationBuilder.UpdateData(
                table: "TenantModules",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000006"),
                column: "ModuleKey",
                value: "payments");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "ModuleDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000011"),
                column: "Key",
                value: "Core");

            migrationBuilder.UpdateData(
                table: "ModuleDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000012"),
                column: "Key",
                value: "IAM");

            migrationBuilder.UpdateData(
                table: "ModuleDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000013"),
                column: "Key",
                value: "Showcase");

            migrationBuilder.UpdateData(
                table: "ModuleDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000014"),
                column: "Key",
                value: "Payments");

            migrationBuilder.UpdateData(
                table: "TenantModules",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000002"),
                column: "ModuleKey",
                value: "Core");

            migrationBuilder.UpdateData(
                table: "TenantModules",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000003"),
                column: "ModuleKey",
                value: "IAM");

            migrationBuilder.UpdateData(
                table: "TenantModules",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000004"),
                column: "ModuleKey",
                value: "Shared");

            migrationBuilder.UpdateData(
                table: "TenantModules",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000005"),
                column: "ModuleKey",
                value: "Showcase");

            migrationBuilder.UpdateData(
                table: "TenantModules",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000006"),
                column: "ModuleKey",
                value: "Payments");
        }
    }
}
