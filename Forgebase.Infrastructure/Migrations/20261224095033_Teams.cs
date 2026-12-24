using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Forgebase.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Teams : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "team",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NormalizedName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_team", x => x.Id);
                    table.ForeignKey(
                        name: "FK_team_organization_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "organization",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "teamMembershipEvent",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeamId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_teamMembershipEvent", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "teamMembership",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TeamId = table.Column<Guid>(type: "uuid", nullable: false),
                    MemberId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsLeader = table.Column<bool>(type: "boolean", nullable: false),
                    AddedById = table.Column<Guid>(type: "uuid", nullable: false),
                    RemovedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RemovedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_teamMembership", x => x.Id);
                    table.ForeignKey(
                        name: "FK_teamMembership_team_TeamId",
                        column: x => x.TeamId,
                        principalTable: "team",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_teamMembership_user_MemberId",
                        column: x => x.MemberId,
                        principalTable: "user",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Startup seeding may already have created these permissions.
            migrationBuilder.Sql("""
                INSERT INTO "permission" ("Id", "CreatedAt", "Description", "IsDeleted", "Name", "UpdatedAt")
                VALUES
                ('90000000-0000-0000-0000-000000000012', '2026-12-09T00:00:00Z', 'View all teams and their rosters', false, 'teams.read', '0001-01-01T00:00:00Z'),
                ('90000000-0000-0000-0000-000000000013', '2026-12-09T00:00:00Z', 'Create teams', false, 'teams.create', '0001-01-01T00:00:00Z'),
                ('90000000-0000-0000-0000-000000000014', '2026-12-09T00:00:00Z', 'Add and remove team members and nominate or replace team leads', false, 'teams.members.manage', '0001-01-01T00:00:00Z')
                ON CONFLICT DO NOTHING;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_team_OrganizationId_NormalizedName",
                table: "team",
                columns: new[] { "OrganizationId", "NormalizedName" },
                unique: true,
                filter: "\"IsDeleted\" = FALSE");

            migrationBuilder.CreateIndex(
                name: "IX_teamMembership_MemberId_RemovedAtUtc",
                table: "teamMembership",
                columns: new[] { "MemberId", "RemovedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_teamMembership_TeamId_MemberId",
                table: "teamMembership",
                columns: new[] { "TeamId", "MemberId" },
                unique: true,
                filter: "\"RemovedAtUtc\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_teamMembershipEvent_OrganizationId_OccurredAtUtc",
                table: "teamMembershipEvent",
                columns: new[] { "OrganizationId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_teamMembershipEvent_TeamId",
                table: "teamMembershipEvent",
                column: "TeamId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "teamMembership");

            migrationBuilder.DropTable(
                name: "teamMembershipEvent");

            migrationBuilder.DropTable(
                name: "team");

            // Grants of these permissions reference them with restricting foreign keys.
            migrationBuilder.Sql("""
                DELETE FROM "rolePermission" WHERE "PermissionId" IN (SELECT "Id" FROM "permission" WHERE "Name" IN ('teams.read', 'teams.create', 'teams.members.manage'));
                DELETE FROM "userPermission" WHERE "PermissionId" IN (SELECT "Id" FROM "permission" WHERE "Name" IN ('teams.read', 'teams.create', 'teams.members.manage'));
                DELETE FROM "permission" WHERE "Name" IN ('teams.read', 'teams.create', 'teams.members.manage');
                """);
        }
    }
}
