using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ST.Persistence.Features.ControlPlane.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class NormalizeModuleKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Module keys have one stored form, lowercase (ModuleKeys.Normalize). Rows written before that rule may differ
            // only in case, which a case-sensitive collation treats as different keys: keep one row per case-insensitive
            // key (the active one, then the one already lowercase) and lowercase the rest. The seed rows are updated below.
            migrationBuilder.Sql("""
                WITH [Ranked] AS (
                    SELECT ROW_NUMBER() OVER (PARTITION BY [TenantId], LOWER([ModuleKey])
                        ORDER BY [IsActive] DESC, CASE WHEN [ModuleKey] = LOWER([ModuleKey]) COLLATE Latin1_General_BIN2 THEN 0 ELSE 1 END, [Id]) AS [Rank]
                    FROM [TenantModules])
                DELETE FROM [Ranked] WHERE [Rank] > 1;
                UPDATE [TenantModules] SET [ModuleKey] = LOWER([ModuleKey]) WHERE [ModuleKey] <> LOWER([ModuleKey]) COLLATE Latin1_General_BIN2;
                WITH [Ranked] AS (
                    SELECT ROW_NUMBER() OVER (PARTITION BY [ScopeTenantId], LOWER([ModuleKey]), [Key]
                        ORDER BY CASE WHEN [ModuleKey] = LOWER([ModuleKey]) COLLATE Latin1_General_BIN2 THEN 0 ELSE 1 END, [Id]) AS [Rank]
                    FROM [ModuleFeatureFlags])
                DELETE FROM [Ranked] WHERE [Rank] > 1;
                UPDATE [ModuleFeatureFlags] SET [ModuleKey] = LOWER([ModuleKey]) WHERE [ModuleKey] <> LOWER([ModuleKey]) COLLATE Latin1_General_BIN2;
                UPDATE [ModuleCatalogue] SET [ModuleKey] = LOWER([ModuleKey]) WHERE [ModuleKey] <> LOWER([ModuleKey]) COLLATE Latin1_General_BIN2;
                UPDATE [ModuleDefinitions] SET [Key] = LOWER([Key]) WHERE [Key] <> LOWER([Key]) COLLATE Latin1_General_BIN2;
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
