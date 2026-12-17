using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ST.Persistence.Features.ControlPlane.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class AddStaffDirectorySearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "ModuleCatalogue",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000021"),
                column: "PermissionKeys",
                value: new[] { "users.view", "users.create", "users.edit", "users.deactivate", "users.manage_roles", "users.manage_permissions", "roles.view", "roles.create", "roles.edit", "roles.delete", "roles.manage_permissions", "menus.view", "menus.create", "menus.edit", "menus.delete", "tasks.assign", "sign_in.view", "sign_in.manage", "staff-directory.search", "tenant-settings.view", "tenant-settings.create", "tenant-settings.update", "tenant-settings.delete", "support.approve" });

            migrationBuilder.InsertData(
                table: "ModuleCatalogue",
                columns: new[] { "Id", "CreatedAt", "CreatedBy", "DisplayOrder", "FeatureFlag", "Icon", "IsActive", "Key", "Kind", "ModuleKey", "OptionalPermissionKeys", "ParentKey", "Path", "PermissionKeys", "Placement", "RoleNames", "RowVersion", "ShowInNavigation", "Title", "UpdatedAt", "UpdatedBy", "Version" },
                values: new object[] { new Guid("0194f700-0000-7000-8000-0000000000a5"), new DateTimeOffset(new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "System", 0, null, "Menu", true, "staff-directory.search", 1, "iam", new string[0], null, "", new string[0], "Sidebar", new string[0], new byte[0], false, "Search active workspace users by name or email for pickers.", null, null, 1 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "ModuleCatalogue",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-0000000000a5"));

            migrationBuilder.UpdateData(
                table: "ModuleCatalogue",
                keyColumn: "Id",
                keyValue: new Guid("0194f700-0000-7000-8000-000000000021"),
                column: "PermissionKeys",
                value: new[] { "users.view", "users.create", "users.edit", "users.deactivate", "users.manage_roles", "users.manage_permissions", "roles.view", "roles.create", "roles.edit", "roles.delete", "roles.manage_permissions", "menus.view", "menus.create", "menus.edit", "menus.delete", "tasks.assign", "sign_in.view", "sign_in.manage", "tenant-settings.view", "tenant-settings.create", "tenant-settings.update", "tenant-settings.delete", "support.approve" });
        }
    }
}
