using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Forgebase.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Projects : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "project",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NormalizedName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Key = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: false),
                    NextIssueNumber = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_project", x => x.Id);
                    table.ForeignKey(
                        name: "FK_project_organization_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "organization",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "issue",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ReporterId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssigneeId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_issue", x => x.Id);
                    table.ForeignKey(
                        name: "FK_issue_project_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "project",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_issue_user_AssigneeId",
                        column: x => x.AssigneeId,
                        principalTable: "user",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_issue_user_ReporterId",
                        column: x => x.ReporterId,
                        principalTable: "user",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Startup seeding may already have created this permission.
            migrationBuilder.Sql("""
                INSERT INTO "permission" ("Id", "CreatedAt", "Description", "IsDeleted", "Name", "UpdatedAt")
                VALUES ('90000000-0000-0000-0000-000000000015', '2026-12-09T00:00:00Z', 'Create projects', false, 'projects.create', '0001-01-01T00:00:00Z')
                ON CONFLICT DO NOTHING;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_issue_AssigneeId",
                table: "issue",
                column: "AssigneeId");

            migrationBuilder.CreateIndex(
                name: "IX_issue_ProjectId_Number",
                table: "issue",
                columns: new[] { "ProjectId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_issue_ReporterId",
                table: "issue",
                column: "ReporterId");

            migrationBuilder.CreateIndex(
                name: "IX_project_OrganizationId_Key",
                table: "project",
                columns: new[] { "OrganizationId", "Key" },
                unique: true,
                filter: "\"IsDeleted\" = FALSE");

            migrationBuilder.CreateIndex(
                name: "IX_project_OrganizationId_NormalizedName",
                table: "project",
                columns: new[] { "OrganizationId", "NormalizedName" },
                unique: true,
                filter: "\"IsDeleted\" = FALSE");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "issue");

            migrationBuilder.DropTable(
                name: "project");

            // Project grants (MembershipGrantScope.Project = 1) and grants of the permission go with the feature.
            migrationBuilder.Sql("""
                DELETE FROM "membershipScopedGrant" WHERE "Scope" = 1;
                DELETE FROM "rolePermission" WHERE "PermissionId" IN (SELECT "Id" FROM "permission" WHERE "Name" = 'projects.create');
                DELETE FROM "userPermission" WHERE "PermissionId" IN (SELECT "Id" FROM "permission" WHERE "Name" = 'projects.create');
                DELETE FROM "permission" WHERE "Name" = 'projects.create';
                """);
        }
    }
}
