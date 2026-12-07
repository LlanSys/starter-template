using Microsoft.EntityFrameworkCore.Migrations;
using ST.Domain.Features.ControlPlane.Tenants;
using ST.Domain.Shared;

#nullable disable

namespace ST.Persistence.Features.ControlPlane.Migrations.SqlServer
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
                ;WITH [Numbered] AS (
                    SELECT [CustomerReference],
                        YEAR(SWITCHOFFSET([CreatedAt], '+00:00')) % 100 AS [JoinedYear],
                        ROW_NUMBER() OVER (ORDER BY [CreatedAt], [Id]) AS [Number]
                    FROM [Tenants]
                    WHERE [CustomerReference] IS NULL AND [IsDemo] = 0 AND [Id] <> '0194f700-0000-7000-8000-000000000001')
                UPDATE [Numbered]
                SET [CustomerReference] = CONCAT('{{code}}-', FORMAT([JoinedYear], '00'), '-', FORMAT([Number], '00000'), '-',
                    FORMAT(98 - ((CAST({{remainder}} AS bigint) * 10000000 + [JoinedYear] * 100000 + [Number]) * 100) % 97, '00'));
                DECLARE @restart nvarchar(200) = CONCAT(N'ALTER SEQUENCE [CustomerNumbers] RESTART WITH ', @@ROWCOUNT + 1);
                EXEC sp_executesql @restart;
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
