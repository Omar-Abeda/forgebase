using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Forgebase.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationRolesAndPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_organizationMembership_OrganizationId_OrgUserId",
                table: "organizationMembership",
                columns: new[] { "OrganizationId", "OrgUserId" });

            migrationBuilder.CreateTable(
                name: "permission",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_permission", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "role",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NormalizedName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_role", x => x.Id);
                    table.ForeignKey(
                        name: "FK_role_organization_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "organization",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "userPermission",
                columns: table => new
                {
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PermissionId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_userPermission", x => new { x.OrganizationId, x.UserId, x.PermissionId });
                    table.ForeignKey(
                        name: "FK_userPermission_organizationMembership_OrganizationId_UserId",
                        columns: x => new { x.OrganizationId, x.UserId },
                        principalTable: "organizationMembership",
                        principalColumns: new[] { "OrganizationId", "OrgUserId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_userPermission_permission_PermissionId",
                        column: x => x.PermissionId,
                        principalTable: "permission",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_userPermission_user_UserId",
                        column: x => x.UserId,
                        principalTable: "user",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "rolePermission",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: true),
                    RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                    PermissionId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rolePermission", x => x.Id);
                    table.ForeignKey(
                        name: "FK_rolePermission_organization_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "organization",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rolePermission_permission_PermissionId",
                        column: x => x.PermissionId,
                        principalTable: "permission",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_rolePermission_role_RoleId",
                        column: x => x.RoleId,
                        principalTable: "role",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "userRole",
                columns: table => new
                {
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoleId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_userRole", x => new { x.OrganizationId, x.UserId, x.RoleId });
                    table.ForeignKey(
                        name: "FK_userRole_organizationMembership_OrganizationId_UserId",
                        columns: x => new { x.OrganizationId, x.UserId },
                        principalTable: "organizationMembership",
                        principalColumns: new[] { "OrganizationId", "OrgUserId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_userRole_role_RoleId",
                        column: x => x.RoleId,
                        principalTable: "role",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_userRole_user_UserId",
                        column: x => x.UserId,
                        principalTable: "user",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "permission",
                columns: new[] { "Id", "CreatedAt", "DeletedAt", "Description", "IsDeleted", "Name", "UpdatedAt" },
                values: new object[,]
                {
                    { new Guid("90000000-0000-0000-0000-000000000001"), new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc), null, "View organization roles and user role assignments", false, "roles.read", new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified) },
                    { new Guid("90000000-0000-0000-0000-000000000002"), new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc), null, "Create, edit and delete organization roles", false, "roles.manage", new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified) },
                    { new Guid("90000000-0000-0000-0000-000000000003"), new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc), null, "Assign and revoke organization user roles", false, "roles.assign", new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified) },
                    { new Guid("90000000-0000-0000-0000-000000000004"), new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc), null, "View the permission catalog and user permission assignments", false, "permissions.read", new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified) },
                    { new Guid("90000000-0000-0000-0000-000000000005"), new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc), null, "Assign and revoke direct organization user permissions", false, "permissions.assign", new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified) }
                });

            migrationBuilder.InsertData(
                table: "role",
                columns: new[] { "Id", "CreatedAt", "DeletedAt", "Description", "IsDeleted", "Name", "NormalizedName", "OrganizationId", "UpdatedAt" },
                values: new object[] { new Guid("91000000-0000-0000-0000-000000000001"), new DateTime(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc), null, "Read-only access to roles and the permission catalog", false, "Viewer", "VIEWER", null, new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified) });

            migrationBuilder.InsertData(
                table: "rolePermission",
                columns: new[] { "Id", "OrganizationId", "PermissionId", "RoleId" },
                values: new object[,]
                {
                    { new Guid("92000000-0000-0000-0000-000000000001"), null, new Guid("90000000-0000-0000-0000-000000000001"), new Guid("91000000-0000-0000-0000-000000000001") },
                    { new Guid("92000000-0000-0000-0000-000000000002"), null, new Guid("90000000-0000-0000-0000-000000000004"), new Guid("91000000-0000-0000-0000-000000000001") }
                });

            migrationBuilder.CreateIndex(
                name: "IX_permission_Name",
                table: "permission",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_role_NormalizedName",
                table: "role",
                column: "NormalizedName",
                unique: true,
                filter: "\"OrganizationId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_role_OrganizationId_NormalizedName",
                table: "role",
                columns: new[] { "OrganizationId", "NormalizedName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rolePermission_OrganizationId",
                table: "rolePermission",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_rolePermission_PermissionId",
                table: "rolePermission",
                column: "PermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_rolePermission_RoleId_PermissionId",
                table: "rolePermission",
                columns: new[] { "RoleId", "PermissionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_userPermission_PermissionId",
                table: "userPermission",
                column: "PermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_userPermission_UserId",
                table: "userPermission",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_userRole_RoleId",
                table: "userRole",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "IX_userRole_UserId",
                table: "userRole",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "rolePermission");

            migrationBuilder.DropTable(
                name: "userPermission");

            migrationBuilder.DropTable(
                name: "userRole");

            migrationBuilder.DropTable(
                name: "permission");

            migrationBuilder.DropTable(
                name: "role");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_organizationMembership_OrganizationId_OrgUserId",
                table: "organizationMembership");
        }
    }
}
