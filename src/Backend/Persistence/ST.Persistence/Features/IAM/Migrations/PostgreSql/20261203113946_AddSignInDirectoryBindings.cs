using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ST.Persistence.Features.IAM.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class AddSignInDirectoryBindings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SignInBindingRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(32)", unicode: false, maxLength: 32, nullable: false),
                    TicketHash = table.Column<string>(type: "character varying(64)", unicode: false, maxLength: 64, nullable: false),
                    RequestedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DeletedBy = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: false, defaultValue: new byte[0])
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SignInBindingRequests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkspaceSignInBindings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(32)", unicode: false, maxLength: 32, nullable: false),
                    DirectoryKey = table.Column<string>(type: "character varying(253)", unicode: false, maxLength: 253, nullable: false),
                    DirectoryLabel = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    AccountCreation = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AutoJoinRoleId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    BoundByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    BoundAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReleaseReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DeletedBy = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "bytea", nullable: false, defaultValue: new byte[0])
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkspaceSignInBindings", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Id", "Action", "Context", "CreatedAt", "CreatedBy", "DeletedAt", "DeletedBy", "Description", "IsActive", "IsDeleted", "Key", "ModuleKey", "Resource", "RowVersion", "TenantId", "UpdatedAt", "UpdatedBy" },
                values: new object[,]
                {
                    { new Guid("0194f700-0000-7000-8000-0000000000a1"), "view", "IAM", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "System", null, null, "View the Microsoft directories and Google domains bound for sign-in.", true, false, "sign_in.view", "iam", "sign_in", new byte[0], new Guid("0194f700-0000-7000-8000-000000000001"), null, null },
                    { new Guid("0194f700-0000-7000-8000-0000000000a2"), "manage", "IAM", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "System", null, null, "Connect and remove Microsoft directories and Google domains for sign-in.", true, false, "sign_in.manage", "iam", "sign_in", new byte[0], new Guid("0194f700-0000-7000-8000-000000000001"), null, null },
                    { new Guid("0194f700-0000-7000-8000-0000000000a3"), "release_sign_in_binding", "ControlPlane", new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "00000000-0000-0000-0000-000000000001", null, null, "Platform operation: release a workspace's sign-in directory binding.", true, false, "control_plane.release_sign_in_binding", "iam", "control_plane", new byte[0], new Guid("0194f700-0000-7000-8000-000000000001"), null, null }
                });

            migrationBuilder.CreateIndex(
                name: "IX_SignInBindingRequests_ExpiresAt",
                table: "SignInBindingRequests",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_SignInBindingRequests_TenantId_TicketHash",
                table: "SignInBindingRequests",
                columns: new[] { "TenantId", "TicketHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkspaceSignInBindings_Provider_DirectoryKey",
                table: "WorkspaceSignInBindings",
                columns: new[] { "Provider", "DirectoryKey" },
                unique: true,
                filter: "\"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_WorkspaceSignInBindings_TenantId",
                table: "WorkspaceSignInBindings",
                column: "TenantId");

            // Grant the new sign-in permissions to existing provisioning-owned administrator roles only; labels and
            // template copies alone are insufficient. New workspaces receive them from the iam-administrator template.
            foreach (var permission in new[] { "sign_in.view", "sign_in.manage" })
            {
                migrationBuilder.Sql(
                    $"""
                    INSERT INTO "RoleClaims" ("RoleId", "ClaimType", "ClaimValue")
                    SELECT role."Id", 'permission', '{permission}'
                    FROM "Roles" AS role
                    WHERE role."Name" = 'Tenant Administrator'
                      AND role."NormalizedName" = 'TENANT ADMINISTRATOR'
                      AND role."TemplateKey" = 'iam-administrator' AND NOT role."IsDeleted"
                      AND NOT EXISTS (SELECT 1 FROM "RoleClaims" AS claim
                          WHERE claim."RoleId" = role."Id" AND claim."ClaimType" = 'permission' AND claim."ClaimValue" = '{permission}');
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SignInBindingRequests");

            migrationBuilder.DropTable(
                name: "WorkspaceSignInBindings");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-0000000000a1"));

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-0000000000a2"));

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-0000000000a3"));
        }
    }
}
