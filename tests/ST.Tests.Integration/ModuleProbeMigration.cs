using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ST.Tests.Integration;

[DbContext(typeof(ModuleProbeDBContext))]
[Migration("20260101000000_ModuleProbe")]
public sealed class ModuleProbeMigration : Migration
{
    public const string TableName = "ModuleProbe";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: TableName,
            columns: table => new
            {
                Id = table.Column<Guid>(nullable: false),
                Number = table.Column<int>(nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_ModuleProbe", row => row.Id));

        migrationBuilder.CreateIndex("IX_ModuleProbe_Number", TableName, "Number");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(TableName);
    }
}
