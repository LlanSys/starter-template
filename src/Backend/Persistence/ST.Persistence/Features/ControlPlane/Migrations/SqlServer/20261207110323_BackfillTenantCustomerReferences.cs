using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ST.Persistence.Features.ControlPlane.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class BackfillTenantCustomerReferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Gives every existing customer workspace a reference, taken from the random end of its ID.
            migrationBuilder.Sql("""
                UPDATE [Tenants]
                SET [CustomerReference] = CONCAT('CUS-', LEFT(RIGHT(UPPER(CONVERT(char(36), [Id])), 8), 4), '-', RIGHT(UPPER(CONVERT(char(36), [Id])), 4))
                WHERE [CustomerReference] IS NULL AND [IsDemo] = 0 AND [Id] <> '0194f700-0000-7000-8000-000000000001';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // References are kept: they may already be in use outside this application.
        }
    }
}
